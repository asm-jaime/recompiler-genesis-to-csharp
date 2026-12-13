using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using GenesisRecompiler.Runtime.Hardware;

namespace GenesisRecompiler.Host;

public sealed class PlayerTwo
{
    private delegate string Choose(ReadOnlySpan<byte> ram);
    private readonly Choose? choose;

    private PlayerTwo(Choose? choose = null)
    {
        this.choose = choose;
    }

    public bool Enabled => choose is not null;

    public static PlayerTwo Start(string romSha1, bool disabled)
    {
        if (disabled)
        {
            return new PlayerTwo();
        }

        return Load(Path.Combine(AppContext.BaseDirectory, "mods"), romSha1, Environment.GetEnvironmentVariable("GENESIS_PAD2_SHA256"));
    }

    public static PlayerTwo Load(string folder, string romSha1, string? approvedHash)
    {
        var library = Path.Combine(folder, "pad2.dll");
        if (string.IsNullOrEmpty(approvedHash) || File.Exists(library) is false)
        {
            return new PlayerTwo();
        }

        try
        {
            var bytes = File.ReadAllBytes(library);
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            if (hash.Equals(approvedHash, StringComparison.OrdinalIgnoreCase) is false)
            {
                throw new InvalidDataException("unapproved SHA-256");
            }

            using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "pad2.json")));
            var root = manifest.RootElement;
            if (root.GetProperty("contract").GetString() != "genesis.player-two/1"
                || root.GetProperty("profiles").TryGetProperty(romSha1, out var profile) is false
                || profile.GetString() is not { } settings)
            {
                throw new InvalidDataException($"unsupported contract or ROM {romSha1}");
            }

            var entry = Assembly.Load(bytes).GetType("PlayerTwoV1", true)!;
            var constructor = entry.GetConstructor([typeof(string)]);
            var method = entry.GetMethod("Choose", BindingFlags.Public | BindingFlags.Instance, [typeof(ReadOnlySpan<byte>)]);
            if (constructor is null || method is null || method.ReturnType != typeof(string) || method.ContainsGenericParameters)
            {
                throw new InvalidDataException("incompatible player two contract");
            }

            var instance = constructor.Invoke([settings]);
            return new PlayerTwo(method.CreateDelegate<Choose>(instance));
        }
        catch (Exception failure)
        {
            Console.Error.WriteLine($"pad2.dll skipped ({failure.GetBaseException().Message})");
            return new PlayerTwo();
        }
    }

    public void SetButtons(GenesisConsole console, GenesisButtons first)
    {
        var second = choose?.Invoke(console.Bus.Ram) switch
        {
            "Up" => GenesisButtons.Up,
            "Down" => GenesisButtons.Down,
            _ => GenesisButtons.None
        };
        console.SetButtons(first, second);
    }
}
