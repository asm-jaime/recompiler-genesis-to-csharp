namespace GenesisRecompiler.Runtime.Video;

public sealed class VideoRegisters
{
    private readonly byte[] registers;

    internal VideoRegisters(byte[] registers)
    {
        this.registers = registers;
    }

    public int Count => registers.Length;
    public byte this[int register] => registers[register];

    public bool HorizontalInterruptEnabled => (registers[0] & 0x10) != 0;
    public bool FullPalette => (registers[0] & 4) != 0;
    public bool CounterLatched => (registers[0] & 2) != 0;
    public bool LeftColumnBlanked => (registers[0] & 0x20) != 0;
    public bool DisplayEnabled => (registers[1] & 0x40) != 0;
    public bool VerticalInterruptEnabled => (registers[1] & 0x20) != 0;
    public bool DmaEnabled => (registers[1] & 0x10) != 0;
    public bool TallDisplay => (registers[1] & 8) != 0;
    public bool Mode5 => (registers[1] & 4) != 0;
    public int VerticalCounterMode => (registers[1] >> 2) & 3;
    public int PlaneATable => (registers[2] & 0x38) << 10;
    public int WindowTable => (registers[3] & WindowTableMask) << 10;
    public int PlaneBTable => (registers[4] & 7) << 13;
    public int SpriteTable => (registers[5] & SpriteTableMask) << 9;
    public int SpriteTableSize => SpriteTableMask switch { 0x7F => 0x200, _ => 0x400 };
    public int Backdrop => registers[7] & 0x3F;
    public int HorizontalInterruptCounter => registers[10];
    public bool ColumnVerticalScroll => (registers[11] & 4) != 0;
    public int HorizontalScrollMode => registers[11] & 3;
    public bool WideMode => (registers[12] & 1) != 0;
    public bool ShadowHighlight => (registers[12] & 8) != 0;
    public int InterlaceMode => (registers[12] >> 1) & 3;
    public int HorizontalScrollTable => (registers[13] & 0x3F) << 10;
    public int AutoIncrement => registers[15];
    public int PlaneColumns => PlaneCells(registers[16] & 3);
    public int PlaneRows => PlaneCells((registers[16] >> 4) & 3);
    public int WindowColumn => registers[17] & 31;
    public bool WindowRight => (registers[17] & 0x80) != 0;
    public int WindowRow => registers[18] & 31;
    public bool WindowDown => (registers[18] & 0x80) != 0;
    public int DmaLength => (registers[20] << 8) | registers[19];
    public int DmaSource => (registers[22] << 8) | registers[21];
    public int DmaSourceHigh => registers[23] & 0x7F;
    public int DmaKind => registers[23] >> 6;
    public int DisplayWidth => WideMode switch { false => 256, true => 320 };
    public int WindowColumns => WideMode switch { false => 32, true => 64 };

    private int WindowTableMask => WideMode switch { false => 0x3E, true => 0x3C };
    private int SpriteTableMask => WideMode switch { false => 0x7F, true => 0x7E };

    private int PlaneCells(int size)
    {
        return size switch
        {
            0 => 32,
            1 => 64,
            3 => 128,
            _ => throw new NotSupportedException("Invalid plane size 2 is not supported yet")
        };
    }
}
