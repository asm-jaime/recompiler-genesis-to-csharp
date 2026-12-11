namespace GenesisRecompiler.Runtime.Video;

public sealed class VerticalScrollTable(VideoMemory memory) : VideoTable(memory)
{
    public PlaneScroll Column(int column)
    {
        return new PlaneScroll(ReadWord(Memory.Vsram, column * 4), ReadWord(Memory.Vsram, column * 4 + 2));
    }
}
