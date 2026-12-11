namespace GenesisRecompiler.Runtime.Video;

public sealed class NameTable(VideoMemory memory, NameTableKind kind) : VideoTable(memory)
{
    private const int PlaneRowMask = 0x1FC0;

    public NameTableKind Kind => kind;

    public int Address => kind switch
    {
        NameTableKind.PlaneA => Registers.PlaneATable,
        NameTableKind.PlaneB => Registers.PlaneBTable,
        _ => Registers.WindowTable
    };

    public int Columns => kind switch
    {
        NameTableKind.Window => Registers.WindowColumns,
        _ => Registers.PlaneColumns
    };

    public CellAttribute Cell(int column, int row)
    {
        if (kind is NameTableKind.Window)
        {
            return new CellAttribute(ReadWord(Memory.Vram, Address + row * Columns * 2 + column * 2));
        }
        var columns = Registers.PlaneColumns;
        var rows = Registers.PlaneRows;
        var rowAddress = ((row & (rows - 1)) * columns * 2) & PlaneRowMask;
        return new CellAttribute(ReadWord(Memory.Vram, Address + rowAddress + (column & (columns - 1)) * 2));
    }
}
