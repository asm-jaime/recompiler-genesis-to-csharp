namespace GenesisRecompiler.Runtime.Video;

public readonly record struct SpriteEntry(int Vertical, int SizeAndLink, int Horizontal, CellAttribute Attribute)
{
    private const int ScreenOrigin = 128;

    public int WidthCells => ((SizeAndLink >> 10) & 3) + 1;
    public int HeightCells => ((SizeAndLink >> 8) & 3) + 1;
    public int Link => SizeAndLink & 0x7F;
    public int ScreenX => Horizontal - ScreenOrigin;
    public int ScreenY => Vertical - ScreenOrigin;
}
