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
}
