namespace GenesisRecompiler.Runtime.Video;

public sealed class PatternArtwork
{
    private const int PixelsPerTile = 64;
    private readonly Dictionary<(string Origin, int Tile), byte[]> graphicTiles = [];
    private readonly Dictionary<string, byte[]> composedTiles = [];

    public bool HasComposedTiles => composedTiles.Count > 0;

    public void AddGraphicTile(string origin, int tile, byte[] indices)
    {
        graphicTiles[(origin, tile)] = Checked(indices);
    }

    public void AddComposedTile(string name, byte[] indices)
    {
        composedTiles[name] = Checked(indices);
    }

    public byte[]? GraphicTile(string origin, int tile)
    {
        return graphicTiles.GetValueOrDefault((origin, tile));
    }

    public byte[]? ComposedTile(string name)
    {
        return composedTiles.GetValueOrDefault(name);
    }

    private byte[] Checked(byte[] indices)
    {
        if (indices.Length != PixelsPerTile || indices.Any(index => index > 15))
        {
            throw new ArgumentException("a tile is 64 pixel indices from 0 to 15", nameof(indices));
        }

        return indices;
    }
}
