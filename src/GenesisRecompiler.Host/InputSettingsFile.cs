using GenesisRecompiler.Runtime.Hardware;
using System.Text.Json;

namespace GenesisRecompiler.Host;

internal sealed class InputSettingsFile(string path)
{
    private const string KeyboardSection = "keyboard";
    private const string GamepadSection = "gamepad";

    private readonly InputNames names = new();
    private readonly JsonSerializerOptions options = new() { WriteIndented = true };

    public InputBindings Load()
    {
        var bindings = new InputBindings();
        if (File.Exists(path) is false)
        {
            return bindings;
        }

        Dictionary<string, Dictionary<string, string>>? sections;
        try
        {
            sections = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(path));
        }
        catch (JsonException failure)
        {
            Console.Error.WriteLine($"settings {Path.GetFullPath(path)} unreadable, using the default controls: {failure.Message}");
            return bindings;
        }

        if (sections is null)
        {
            return bindings;
        }

        Read(sections, KeyboardSection, InputDevice.Keyboard, bindings);
        Read(sections, GamepadSection, InputDevice.Gamepad, bindings);
        return bindings;
    }

    public void Save(InputBindings bindings)
    {
        var sections = new Dictionary<string, Dictionary<string, string>>
        {
            [KeyboardSection] = Write(InputDevice.Keyboard, bindings),
            [GamepadSection] = Write(InputDevice.Gamepad, bindings)
        };
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonSerializer.Serialize(sections, options));
    }

    private void Read(Dictionary<string, Dictionary<string, string>> sections, string section, InputDevice device, InputBindings bindings)
    {
        if (sections.TryGetValue(section, out var entries) is false)
        {
            return;
        }

        foreach (var button in bindings.Buttons)
        {
            if (entries.TryGetValue(button.ToString(), out var name) && names.Code(device, name) is { } code)
            {
                bindings.Bind(device, button, code);
            }
        }
    }

    private Dictionary<string, string> Write(InputDevice device, InputBindings bindings)
    {
        return bindings.Buttons.ToDictionary(button => button.ToString(), button => names.Name(device, bindings.Binding(device, button)));
    }
}
