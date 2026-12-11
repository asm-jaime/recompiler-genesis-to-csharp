namespace GenesisRecompiler.Comparator.Emulator;

[Flags]
public enum GenesisButtons : byte
{
    None = 0,
    Up = 1,
    Down = 2,
    Left = 4,
    Right = 8,
    B = 16,
    C = 32,
    A = 64,
    Start = 128
}

public sealed class GenesisPad
{
    public GenesisButtons Buttons { get; set; }
    public byte Control { get; private set; }
    public byte Data { get; private set; } = 0x7F;

    public void WriteControl(byte value)
    {
        Control = value;
    }

    public void WriteData(byte value)
    {
        Data = value;
    }

    public byte ReadData()
    {
        var high = (Control & 0x40) == 0 || (Data & 0x40) != 0;
        var input = 0x40 | (0x3F & ~(int)Buttons);
        if (high is false)
        {
            input = 0x33 & ~(((int)Buttons & 3) | (((int)Buttons >> 2) & 0x30));
        }
        var outputMask = 0x80 | Control;
        return (byte)((Data & outputMask) | (input & ~outputMask));
    }
}
