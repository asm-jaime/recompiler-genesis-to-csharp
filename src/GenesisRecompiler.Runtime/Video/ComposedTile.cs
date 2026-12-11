namespace GenesisRecompiler.Runtime.Video;

public sealed class ComposedTile(string name, byte[] bytes, long firstFrame, TilePlacement placement)
{
    public string Name => name;
    public byte[] Bytes => bytes;
    public long FirstFrame => firstFrame;
    public TilePlacement Placement => placement;
    public int PaletteLine { get; internal set; }
    public int[] PaletteColors { get; internal set; } = [];
    internal long PaletteScore { get; set; } = -1;
}
