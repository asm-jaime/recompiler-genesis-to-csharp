namespace GenesisRecompiler.Runtime.Hardware;

public sealed class ControllerPorts
{
    public const uint FirstRegister = 0xA10002;
    public const uint RegisterEnd = 0xA10020;

    private const uint FirstDataPort = 0xA10003;
    private const uint FirstControlPort = 0xA10009;
    private const int PortCount = 3;
    private const byte SelectLine = 0x40;
    private const byte LatchBit = 0x80;
    private const byte InputLines = 0x7F;
    private const byte SelectHighButtons = 0x3F;
    private const byte SelectLowDirections = 0x03;
    private const byte SelectLowLines = 0x33;
    private const int SelectLowButtonShift = 2;
    private const byte SelectLowButtons = 0x30;

    private readonly byte[] data = new byte[PortCount];
    private readonly byte[] control = new byte[PortCount];

    public GenesisButtons First { get; set; }

    public GenesisButtons Second { get; set; }

    public byte Read(uint address)
    {
        var register = address | 1;
        if (register is >= FirstDataPort and < FirstControlPort)
        {
            var port = (int)(register - FirstDataPort) / 2;
            var output = control[port];
            return (byte)((data[port] & (output | LatchBit)) | (Lines(port) & ~output & InputLines));
        }

        if (register is >= FirstControlPort and < FirstControlPort + PortCount * 2)
        {
            return control[(int)(register - FirstControlPort) / 2];
        }

        return 0;
    }

    public void Write(uint address, byte value)
    {
        var register = address | 1;
        if (register is >= FirstDataPort and < FirstControlPort)
        {
            data[(int)(register - FirstDataPort) / 2] = value;
            return;
        }

        if (register is >= FirstControlPort and < FirstControlPort + PortCount * 2)
        {
            control[(int)(register - FirstControlPort) / 2] = value;
        }
    }

    private byte Lines(int port)
    {
        if (port >= 2)
        {
            return InputLines;
        }

        var buttons = port switch
        {
            0 => First,
            _ => Second
        };
        var pressed = (int)WithoutOppositeDirections(buttons);
        var selectHigh = (control[port] & SelectLine) == 0 || (data[port] & SelectLine) != 0;
        if (selectHigh)
        {
            return (byte)(SelectLine | (~pressed & SelectHighButtons));
        }

        var selectLowPressed = (pressed & SelectLowDirections) | ((pressed >> SelectLowButtonShift) & SelectLowButtons);
        return (byte)(~selectLowPressed & SelectLowLines);
    }

    private GenesisButtons WithoutOppositeDirections(GenesisButtons buttons)
    {
        var result = buttons;
        if (buttons.HasFlag(GenesisButtons.Up) && buttons.HasFlag(GenesisButtons.Down))
        {
            result &= ~(GenesisButtons.Up | GenesisButtons.Down);
        }

        if (buttons.HasFlag(GenesisButtons.Left) && buttons.HasFlag(GenesisButtons.Right))
        {
            result &= ~(GenesisButtons.Left | GenesisButtons.Right);
        }

        return result;
    }
}
