namespace GenesisRecompiler.Runtime.Hardware;

public sealed class GamePads
{
    public const byte StandardPadIdentity = 0x0D;
    public const byte NothingConnectedIdentity = 0x0F;

    private const int RecordCount = 8;
    private const int RecordLength = 10;
    private const int FirstRecord = 0xFC06;
    private const int RecordsPerPort = 4;
    private const int FirstIdentity = 0xFBFC;
    private const int HeldOffset = 2;
    private const int PressedOffset = 3;
    private const ushort NoRecord = 0xFFFF;
    private const ushort StandardPadRecord = 0;
    public const uint FirstPortAddress = 0xA10003;
    private const uint SecondPortAddress = 0xA10005;

    public GenesisButtons First { get; set; }

    public GenesisButtons Second { get; set; }

    public void WriteRecords(byte[] ram)
    {
        for (var record = 0; record < RecordCount; record++)
        {
            WriteWord(ram, FirstRecord + record * RecordLength, NoRecord);
        }

        WritePad(ram, 0, First);
        WritePad(ram, 1, Second);
    }

    public byte Identify(uint portAddress)
    {
        return (portAddress & 0xFFFFFF) switch
        {
            FirstPortAddress or SecondPortAddress => StandardPadIdentity,
            _ => NothingConnectedIdentity
        };
    }

    public GenesisButtons WithoutOppositeDirections(GenesisButtons buttons)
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

    private void WritePad(byte[] ram, int port, GenesisButtons buttons)
    {
        var record = FirstRecord + port * RecordsPerPort * RecordLength;
        var held = (byte)WithoutOppositeDirections(buttons);
        var previous = ram[record + HeldOffset];
        WriteWord(ram, record, StandardPadRecord);
        ram[record + HeldOffset] = held;
        ram[record + PressedOffset] = (byte)((previous ^ held) & held);
        ram[FirstIdentity + port] = StandardPadIdentity;
    }

    private void WriteWord(byte[] ram, int address, ushort value)
    {
        ram[address] = (byte)(value >> 8);
        ram[address + 1] = (byte)value;
    }
}
