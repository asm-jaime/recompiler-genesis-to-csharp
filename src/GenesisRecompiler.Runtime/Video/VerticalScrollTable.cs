namespace GenesisRecompiler.Runtime.Video;

public sealed class VerticalScrollTable(VideoMemory memory) : VideoTable(memory)
{
    private const int WideModeLastColumn = 19;

    public int WideModeLeftColumn
    {
        get
        {
            var lastColumn = Column(WideModeLastColumn);
            return lastColumn.PlaneA & lastColumn.PlaneB;
        }
    }

    public PlaneScroll Column(int column)
    {
        return new PlaneScroll(ReadWord(Memory.Vsram, column * 4), ReadWord(Memory.Vsram, column * 4 + 2));
    }
}
