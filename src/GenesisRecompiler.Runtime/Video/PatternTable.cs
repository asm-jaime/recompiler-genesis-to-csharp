namespace GenesisRecompiler.Runtime.Video;

public sealed class PatternTable(VideoMemory memory) : VideoTable(memory), IPatternPixels
{
    private const int TileMask = 0x7FF;
    private const int BytesPerTile = 32;
    private const int BytesPerRow = 4;

    public int Pixel(int tile, int column, int row)
    {
        var pair = Memory.Vram[(tile & TileMask) * BytesPerTile + row * BytesPerRow + column / 2];
        var shift = (column & 1) switch { 0 => 4, _ => 0 };
        return (pair >> shift) & 15;
    }

    public uint Row(int tile, int row)
    {
        var start = (tile & TileMask) * BytesPerTile + row * BytesPerRow;
        var vram = Memory.Vram;
        return ((uint)vram[start] << 24) | ((uint)vram[start + 1] << 16) | ((uint)vram[start + 2] << 8) | vram[start + 3];
    }
}
