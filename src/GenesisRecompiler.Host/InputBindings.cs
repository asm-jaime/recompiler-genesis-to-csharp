using GenesisRecompiler.Runtime.Hardware;

namespace GenesisRecompiler.Host;

internal enum InputDevice
{
    Keyboard,
    Gamepad
}

internal sealed class InputBindings
{
    private const int KeyReturn = 13;
    private const int GamepadSouth = 0;
    private const int GamepadEast = 1;
    private const int GamepadNorth = 3;
    private const int GamepadStart = 6;
    private const int GamepadUp = 11;
    private const int GamepadDown = 12;
    private const int GamepadLeft = 13;
    private const int GamepadRight = 14;

    private readonly Dictionary<InputDevice, Dictionary<GenesisButtons, int>> bindings = [];

    public InputBindings()
    {
        RestoreDefaults(InputDevice.Keyboard);
        RestoreDefaults(InputDevice.Gamepad);
    }

    public IReadOnlyList<GenesisButtons> Buttons { get; } =
    [
        GenesisButtons.Up,
        GenesisButtons.Down,
        GenesisButtons.Left,
        GenesisButtons.Right,
        GenesisButtons.A,
        GenesisButtons.B,
        GenesisButtons.C,
        GenesisButtons.Start
    ];

    public int Binding(InputDevice device, GenesisButtons button)
    {
        return bindings[device][button];
    }

    public void Bind(InputDevice device, GenesisButtons button, int code)
    {
        var deviceBindings = bindings[device];
        var previous = deviceBindings[button];
        foreach (var other in Buttons)
        {
            if (other != button && deviceBindings[other] == code)
            {
                deviceBindings[other] = previous;
            }
        }

        deviceBindings[button] = code;
    }

    public void RestoreDefaults(InputDevice device)
    {
        bindings[device] = Defaults(device);
    }

    public GenesisButtons KeyboardButtons(IEnumerable<int> keys)
    {
        return Held(InputDevice.Keyboard, keys);
    }

    public GenesisButtons GamepadButtons(IEnumerable<byte> buttons)
    {
        return Held(InputDevice.Gamepad, buttons.Select(button => (int)button));
    }

    private GenesisButtons Held(InputDevice device, IEnumerable<int> codes)
    {
        var held = GenesisButtons.None;
        foreach (var code in codes)
        {
            foreach (var (button, bound) in bindings[device])
            {
                if (bound == code)
                {
                    held |= button;
                }
            }
        }

        return held;
    }

    private Dictionary<GenesisButtons, int> Defaults(InputDevice device)
    {
        return device switch
        {
            InputDevice.Keyboard => new Dictionary<GenesisButtons, int>
            {
                [GenesisButtons.Up] = Sdl.KeyUp,
                [GenesisButtons.Down] = Sdl.KeyDown,
                [GenesisButtons.Left] = Sdl.KeyLeft,
                [GenesisButtons.Right] = Sdl.KeyRight,
                [GenesisButtons.A] = 'z',
                [GenesisButtons.B] = 'x',
                [GenesisButtons.C] = 'c',
                [GenesisButtons.Start] = KeyReturn
            },
            _ => new Dictionary<GenesisButtons, int>
            {
                [GenesisButtons.Up] = GamepadUp,
                [GenesisButtons.Down] = GamepadDown,
                [GenesisButtons.Left] = GamepadLeft,
                [GenesisButtons.Right] = GamepadRight,
                [GenesisButtons.A] = GamepadNorth,
                [GenesisButtons.B] = GamepadEast,
                [GenesisButtons.C] = GamepadSouth,
                [GenesisButtons.Start] = GamepadStart
            }
        };
    }
}
