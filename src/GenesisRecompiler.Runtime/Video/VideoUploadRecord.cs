namespace GenesisRecompiler.Runtime.Video;

public sealed class VideoUploadRecord(VideoUpload upload, int slot)
{
    private const int BytesPerTile = 32;
    private const int TileOrderIncrement = 2;
    public VideoUpload Upload => upload;
    public int Slot => slot;
    public string? Name { get; internal set; }
    public List<byte> Content { get; } = [];
    public bool Drawn { get; internal set; }
    public long FirstFrame { get; internal set; }
    public int PaletteLine { get; internal set; }
    public int[] PaletteColors { get; internal set; } = [];
    public Dictionary<int, TilePlacement> Placements { get; private set; } = [];
    public int Phase => upload.Destination & (BytesPerTile - 1);
    public bool InTileOrder => upload.Kind is VideoUploadKind.DataPort or VideoUploadKind.BusDma
        && upload.Target is VideoTarget.Vram
        && upload.Increment == TileOrderIncrement
        && (upload.Destination & 1) == 0
        && Name is not null;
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
