namespace GenesisRecompiler.Runtime.Video;

public readonly record struct CellAttribute(int Value)
{
    public int Tile => Value & 0x7FF;
    public int PaletteLine => (Value >> 13) & 3;
    public bool Priority => (Value & 0x8000) != 0;
    public bool HorizontalFlip => (Value & 0x800) != 0;
    public bool VerticalFlip => (Value & 0x1000) != 0;
}
