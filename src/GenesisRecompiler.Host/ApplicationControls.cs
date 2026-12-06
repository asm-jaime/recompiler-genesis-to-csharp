using GenesisRecompiler.Runtime.Hardware;

namespace GenesisRecompiler.Host;

internal readonly record struct ApplicationPadState(GenesisButtons Held, GenesisButtons Pressed, GenesisButtons Released);

internal sealed class ApplicationControls
{
    private const int StickDeadZone = 16000;
    private readonly HashSet<int> keys = [];
    private readonly HashSet<int> keyPresses = [];
    private readonly Dictionary<int, HashSet<byte>> controllers = [];
    private readonly HashSet<byte> controllerPresses = [];
    private readonly Dictionary<(int Instance, byte Axis), GenesisButtons> sticks = [];
    private GenesisButtons previous;

    public InputBindings Bindings { get; set; } = new();

    public bool LeftStickMoves { get; init; }

    public void SetKey(int key, bool pressed)
    {
        if (pressed)
        {
            if (keys.Add(key))
            {
                keyPresses.Add(key);
            }
        }
        else
        {
            keys.Remove(key);
        }
    }

    public bool TakeKeyPress(int key)
    {
        return keyPresses.Remove(key);
    }

    public int? TakeAnyKeyPress()
    {
        if (keyPresses.Count == 0)
        {
            return null;
        }

        var key = keyPresses.First();
        keyPresses.Clear();
        return key;
    }

    public int? TakeAnyControllerPress()
    {
        if (controllerPresses.Count == 0)
        {
            return null;
        }

        var button = controllerPresses.First();
        controllerPresses.Clear();
        return button;
    }

    public void ClearPresses()
    {
        keyPresses.Clear();
        controllerPresses.Clear();
    }

    public void SetControllerButton(int instance, byte button, bool pressed)
    {
        if (controllers.TryGetValue(instance, out var buttons) is false)
        {
            buttons = [];
            controllers.Add(instance, buttons);
        }
        if (pressed)
        {
            if (buttons.Add(button))
            {
                controllerPresses.Add(button);
            }
        }
        else
        {
            buttons.Remove(button);
        }
    }

    public void SetControllerAxis(int instance, byte axis, short value)
    {
        if (LeftStickMoves is false || axis > 1)
        {
            return;
        }
        var direction = (axis, value) switch
        {
            (0, < -StickDeadZone) => GenesisButtons.Left,
            (0, > StickDeadZone) => GenesisButtons.Right,
            (1, < -StickDeadZone) => GenesisButtons.Up,
            (1, > StickDeadZone) => GenesisButtons.Down,
            _ => GenesisButtons.None
        };
        sticks[(instance, axis)] = direction;
    }

    public void RemoveController(int instance)
    {
        controllers.Remove(instance);
        sticks.Remove((instance, 0));
        sticks.Remove((instance, 1));
    }

    public void LoseFocus()
    {
        keys.Clear();
        controllers.Clear();
        sticks.Clear();
        ClearPresses();
    }

    public ApplicationPadState AdvanceTick()
    {
        var held = Bindings.KeyboardButtons(keys);
        foreach (var buttons in controllers.Values)
        {
            held |= Bindings.GamepadButtons(buttons);
        }
        foreach (var direction in sticks.Values)
        {
            held |= direction;
        }
        var state = new ApplicationPadState(held, held & ~previous, previous & ~held);
        previous = held;
        return state;
    }
}
