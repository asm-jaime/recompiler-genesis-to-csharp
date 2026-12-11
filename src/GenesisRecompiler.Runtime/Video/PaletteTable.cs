namespace GenesisRecompiler.Runtime.Video;

public sealed class PaletteTable(VideoMemory memory) : VideoTable(memory)
{
    private const int ColorsPerLine = 16;
    private const int ReducedPaletteMask = 0x49;

    public int Packed(int line, int index)
    {
        return ReadWord(Memory.Cram, (line * ColorsPerLine + index) * 2);
    }

    public int Rgb(int line, int index, ColorIntensity intensity)
    {
        var packed = Packed(line, index);
        if (Registers.FullPalette is false)
        {
            packed &= ReducedPaletteMask;
        }
        return (Level(packed & 7, intensity) << 16) | (Level((packed >> 3) & 7, intensity) << 8) | Level((packed >> 6) & 7, intensity);
    }

    private int Level(int component, ColorIntensity intensity)
    {
        return intensity switch
        {
            ColorIntensity.Shadow => component * 17,
            ColorIntensity.Highlight => (component + 7) * 17,
            _ => component * 34
        };
    }
}
