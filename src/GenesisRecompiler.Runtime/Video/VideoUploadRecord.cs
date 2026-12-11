namespace GenesisRecompiler.Runtime.Video;

public sealed class VideoUploadRecord(VideoUpload upload, int slot)
{
    public VideoUpload Upload => upload;
    public int Slot => slot;
    public string? Name { get; internal set; }
    public List<byte> Content { get; } = [];
    public bool Drawn { get; internal set; }
    public long FirstFrame { get; internal set; }
    public int PaletteLine { get; internal set; }
    public int[] PaletteColors { get; internal set; } = [];
    public Dictionary<int, TilePlacement> Placements { get; private set; } = [];
    internal long PaletteScore { get; set; }
    internal long LayoutFrame { get; set; }
    internal List<int> VramAddresses { get; } = [];
    internal int References { get; set; }
    internal bool Ended { get; set; }

    internal void TakeDrawing(VideoUploadRecord drawn)
    {
        Drawn = true;
        FirstFrame = drawn.FirstFrame;
        PaletteLine = drawn.PaletteLine;
        PaletteColors = drawn.PaletteColors;
        PaletteScore = drawn.PaletteScore;
        Placements = drawn.Placements;
        LayoutFrame = drawn.LayoutFrame;
    }
}
