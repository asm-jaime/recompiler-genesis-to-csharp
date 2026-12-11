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
    private readonly uint[]?[] resolvedRows = new uint[TileCount][];
    private readonly Dictionary<byte[], uint[]> packedRows = new(ReferenceEqualityComparer.Instance);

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

    public uint Row(int tile, int row)
    {
        tile &= TileMask;
        var indices = resolved[tile] ?? Resolve(tile);
        if (indices.Length == 0)
        {
            return patterns.Row(tile, row);
        }

        ReplacedPixels += CellSize;
        return resolvedRows[tile]![row];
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
        resolvedRows[tile] = Packed(indices);
        return indices;
    }

    private uint[] Packed(byte[] indices)
    {
        if (packedRows.TryGetValue(indices, out var rows))
        {
            return rows;
        }

        rows = new uint[CellSize];
        if (indices.Length != 0)
        {
            for (var index = 0; index < CellSize * CellSize; index++)
            {
                rows[index / CellSize] = (rows[index / CellSize] << 4) | (uint)(indices[index] & 15);
            }
        }

        packedRows[indices] = rows;
        return rows;
    }

    private void Invalidate(int tile)
    {
        resolved[tile] = null;
    }
}
