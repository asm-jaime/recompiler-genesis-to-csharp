using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using GenesisRecompiler.Runtime.Hardware;

namespace GenesisRecompiler.Host;

public sealed class GameMods
{
    private const string PlayerContract = "genesis.player-two/1";
    private const string ColorContract = "genesis.sprite-color/1";
    private delegate string Choose(ReadOnlySpan<byte> ram);
    private Choose? choose;
    private Func<int, int, int, int>? recolor;

    public bool HasPlayerTwo => choose is not null;

    public static GameMods Start(string romSha1, bool disabled)
    {
        var approvals = Path.Combine(AppContext.BaseDirectory, "trusted-mods.txt");
        if (disabled || File.Exists(approvals) is false)
        {
            return new GameMods();
        }

        try
        {
            return Load(Path.Combine(AppContext.BaseDirectory, "mods"), romSha1, File.ReadAllText(approvals));
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"mods skipped ({failure.Message})");
            return new GameMods();
        }
    }

    public static GameMods Load(string folder, string romSha1, string? approvals)
    {
        var mods = new GameMods();
        if (string.IsNullOrWhiteSpace(approvals) || Directory.Exists(folder) is false)
        {
            return mods;
        }

        var approved = approvals.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var packages = new List<Package>();
        foreach (var path in Directory.EnumerateFiles(folder, "*.json"))
        {
            try
            {
                using var manifest = JsonDocument.Parse(File.ReadAllBytes(path));
                var root = manifest.RootElement;
                var contract = root.GetProperty("contract").GetString();
                if (contract is not (PlayerContract or ColorContract)
                    || root.GetProperty("profiles").TryGetProperty(romSha1, out var profile) is false
                    || profile.GetString() is not { } settings)
                {
                    throw new InvalidDataException($"unsupported contract or ROM {romSha1}");
                }

                var bytes = File.ReadAllBytes(Path.ChangeExtension(path, ".dll"));
                if (approved.Contains(Convert.ToHexString(SHA256.HashData(bytes))) is false)
                {
                    throw new InvalidDataException("unapproved DLL SHA-256");
                }

                packages.Add(new Package(Path.GetFileNameWithoutExtension(path), contract, settings, bytes));
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException
                or InvalidOperationException or KeyNotFoundException or InvalidDataException)
            {
                Console.Error.WriteLine($"{path} skipped ({failure.Message})");
            }
        }

        foreach (var group in packages.GroupBy(package => package.Contract))
        {
            if (group.Count() > 1)
            {
                Console.Error.WriteLine($"conflicting mods for {group.Key} skipped ({string.Join(", ", group.Select(package => package.Name))})");
                continue;
            }

            mods.Bind(group.Single());
        }
        return mods;
    }

    private void Bind(Package package)
    {
        try
        {
            switch (package.Contract)
            {
                case PlayerContract:
                    choose = package.Bind<Choose>("PlayerTwoV1", "Choose");
                    break;
                case ColorContract:
                    recolor = package.Bind<Func<int, int, int, int>>("SpriteColorV1", "Recolor");
                    break;
            }
            Console.WriteLine($"loaded mod {package.Name} ({package.Contract})");
        }
        catch (Exception failure)
        {
            Console.Error.WriteLine($"{package.Name} skipped ({failure.GetBaseException().Message})");
        }
    }

    public void Attach(GenesisConsole console)
    {
        if (recolor is not null)
        {
            console.Renderer.SpriteColor = Recolor;
        }
    }

    private int Recolor(int tile, int paletteIndex, int rgb)
    {
        try
        {
            return recolor?.Invoke(tile, paletteIndex, rgb) ?? rgb;
        }
        catch (Exception failure)
        {
            recolor = null;
            Console.Error.WriteLine($"sprite color mod disabled ({failure.Message})");
            return rgb;
        }
    }

    public void SetButtons(GenesisConsole console, GenesisButtons first)
    {
        var second = GenesisButtons.None;
        if (choose is not null)
        {
            try
            {
                second = choose(console.Bus.Ram) switch
                {
                    "Up" => GenesisButtons.Up,
                    "Down" => GenesisButtons.Down,
                    "Left" => GenesisButtons.Left,
                    "Right" => GenesisButtons.Right,
                    "A" => GenesisButtons.A,
                    "B" => GenesisButtons.B,
                    "C" => GenesisButtons.C,
                    "Start" => GenesisButtons.Start,
                    _ => GenesisButtons.None
                };
            }
            catch (Exception failure)
            {
                choose = null;
                Console.Error.WriteLine($"player two mod disabled ({failure.Message})");
            }
        }
        console.SetButtons(first, second);
    }

    private sealed record Package(string Name, string Contract, string Settings, byte[] Bytes)
    {
        public TDelegate Bind<TDelegate>(string typeName, string methodName) where TDelegate : Delegate
        {
            var entry = Assembly.Load(Bytes).GetType(typeName, true)!;
            var constructor = entry.GetConstructor([typeof(string)]);
            var signature = typeof(TDelegate).GetMethod("Invoke")!;
            var parameters = signature.GetParameters().Select(parameter => parameter.ParameterType).ToArray();
            var method = entry.GetMethod(methodName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.ExactBinding, parameters);
            if (constructor is null || method is null || method.ReturnType != signature.ReturnType || method.ContainsGenericParameters)
            {
                throw new InvalidDataException($"incompatible {Contract} entry");
            }

            return method.CreateDelegate<TDelegate>(constructor.Invoke([Settings]));
        }
    }
}
