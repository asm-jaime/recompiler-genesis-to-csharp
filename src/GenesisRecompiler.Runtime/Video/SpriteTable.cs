namespace GenesisRecompiler.Runtime.Video;

public sealed class SpriteTable(VideoMemory memory) : VideoTable(memory)
{
    private const int BytesPerEntry = 8;

    public int Address => Registers.SpriteTable;

    public SpriteEntry Entry(int link)
    {
        var cached = link * BytesPerEntry;
        var address = Address + cached;
        return new SpriteEntry(
            ReadWord(Memory.SpriteCache, cached) & 0x1FF,
            ReadWord(Memory.SpriteCache, cached + 2),
            ReadWord(Memory.Vram, address + 6) & 0x1FF,
            new CellAttribute(ReadWord(Memory.Vram, address + 4)));
    }
}
