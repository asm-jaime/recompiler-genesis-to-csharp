namespace GenesisRecompiler.Runtime.Video;

public sealed class ReplacedPatterns : IPatternPixels
{
    private const int TileCount = 2048;
    private const int TileMask = TileCount - 1;
    private const int CellSize = 8;
    private readonly VideoUploadRecorder recorder;
    private readonly PatternTable patterns;
    private readonly PatternArtwork artwork;
    private readonly byte[]?[] resolved = new byte[TileCount][];
    private readonly byte[] original = [];

    public ReplacedPatterns(VideoUploadRecorder recorder, PatternTable patterns, PatternArtwork artwork)
    {
        this.recorder = recorder;
        this.patterns = patterns;
        this.artwork = artwork;
        recorder.TileChanged += Invalidate;
    }

    public long ReplacedPixels { get; private set; }

    public int Pixel(int tile, int column, int row)
    {
        tile &= TileMask;
        var indices = resolved[tile] ?? Resolve(tile);
        if (indices.Length == 0)
        {
            return patterns.Pixel(tile, column, row);
        }
        ReplacedPixels++;
        return indices[row * CellSize + column];
    }

    private byte[] Resolve(int tile)
    {
        var indices = original;
        if (recorder.OriginOfTile(tile) is { } origin && artwork.GraphicTile(origin.Upload, origin.Tile) is { } graphic)
        {
            indices = graphic;
        }
        else if (artwork.HasComposedTiles && artwork.ComposedTile(recorder.ContentName(tile)) is { } composed)
        {
            indices = composed;
        }
        resolved[tile] = indices;
        return indices;
    }

    private void Invalidate(int tile)
    {
        resolved[tile] = null;
    }
}
