using System.Runtime.InteropServices;

namespace GenesisRecompiler.Host;

internal sealed class InputNames
{
    private const int UnknownKey = 0;
    private const int InvalidGamepadButton = -1;

    public string Name(InputDevice device, int code)
    {
        var name = device switch
        {
            InputDevice.Keyboard => Sdl.SDL_GetKeyName(code),
            _ => Sdl.SDL_GameControllerGetStringForButton(code)
        };
        return Marshal.PtrToStringUTF8(name) ?? string.Empty;
    }

    public int? Code(InputDevice device, string name)
    {
        if (device is InputDevice.Keyboard)
        {
            var key = Sdl.SDL_GetKeyFromName(name);
            if (key == UnknownKey)
            {
                return null;
            }

            return key;
        }

        var button = Sdl.SDL_GameControllerGetButtonFromString(name);
        if (button == InvalidGamepadButton)
        {
            return null;
        }

        return button;
    }
}
