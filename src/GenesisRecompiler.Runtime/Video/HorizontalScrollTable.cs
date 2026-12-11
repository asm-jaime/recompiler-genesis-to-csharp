namespace GenesisRecompiler.Runtime.Video;

public sealed class HorizontalScrollTable(VideoMemory memory) : VideoTable(memory)
{
    private const int ScrollMask = 0x3FF;

    public int Address => Registers.HorizontalScrollTable;

    public PlaneScroll Line(int line)
    {
        var lineMask = Registers.HorizontalScrollMode switch { 0 => 0, 1 => 7, 2 => 0xF8, _ => 0xFF };
        var address = Address + (line & lineMask) * 4;
        return new PlaneScroll(ReadWord(Memory.Vram, address) & ScrollMask, ReadWord(Memory.Vram, address + 2) & ScrollMask);
    }
}
