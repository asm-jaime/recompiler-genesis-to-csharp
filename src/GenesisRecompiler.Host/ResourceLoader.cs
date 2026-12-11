using GenesisRecompiler.Runtime.Video;

namespace GenesisRecompiler.Host;

public sealed class ResourceLoader
{
    private const int TilesPerRow = 16;
    private const int TileSize = 8;
    private const int HighestIndex = 15;
    private const string IndexFile = "resources.txt";
    private const string GraphicsFolder = "graphics";
    private const string ComposedKind = "Composed";
    private const string HowTo = "see resources.howto/howto.change-png-resource.txt";

    public ResourceLoading Load(string folder)
    {
        var artwork = new PatternArtwork();
        var refusals = new List<string>();
        var graphics = 0;
        var composedTiles = 0;
        foreach (var line in File.ReadAllLines(Path.Combine(folder, IndexFile)))
        {
            var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
            {
                continue;
            }

            var name = words[0];
            var fields = words.Skip(1).Select(word => word.Split('=', 2)).Where(pair => pair.Length == 2).ToDictionary(pair => pair[0], pair => pair[1]);
            if (fields.TryGetValue("kind", out var kind) is false || fields.TryGetValue("tiles", out var tilesText) is false
                || int.TryParse(tilesText, out var tiles) is false)
            {
                continue;
            }

            var path = Path.Combine(folder, GraphicsFolder, $"{name}.png");
            if (File.Exists(path) is false)
            {
                continue;
            }

            try
            {
                if (kind == ComposedKind)
                {
                    foreach (var (tileName, indices) in Tiles(path, ComposedLayout(path)))
                    {
                        artwork.AddComposedTile(tileName, indices);
                        composedTiles++;
                    }
                }
                else
                {
                    foreach (var (tile, indices) in Tiles(path, GraphicLayout(path, tiles)))
                    {
                        artwork.AddGraphicTile(name, int.Parse(tile), indices);
                    }

                    graphics++;
                }
            }
            catch (InvalidDataException refusal)
            {
                refusals.Add($"{GraphicsFolder}/{name}.png refused: {refusal.Message}; {HowTo}");
            }
        }

        return new ResourceLoading(artwork, graphics, composedTiles, refusals);
    }

    private List<(string Key, TilePlacement Position)> GraphicLayout(string path, int tiles)
    {
        var layoutPath = Path.ChangeExtension(path, ".layout.txt");
        if (File.Exists(layoutPath) is false)
        {
            return Enumerable.Range(0, tiles)
                .Select(tile => (tile.ToString(), new TilePlacement(tile % TilesPerRow * TileSize, tile / TilesPerRow * TileSize)))
                .ToList();
        }

        var layout = Layout(layoutPath);
        foreach (var (key, _) in layout)
        {
            if (key.StartsWith("tile ") is false || int.TryParse(key[5..], out _) is false)
            {
                throw new InvalidDataException($"{Path.GetFileName(layoutPath)} names \"{key}\" where \"tile N\" is expected");
            }
        }

        return layout.Select(entry => (entry.Key[5..], entry.Position)).ToList();
    }

    private List<(string Key, TilePlacement Position)> ComposedLayout(string path)
    {
        var layoutPath = Path.ChangeExtension(path, ".layout.txt");
        if (File.Exists(layoutPath) is false)
        {
            throw new InvalidDataException($"its layout {Path.GetFileName(layoutPath)} is missing");
        }

        return Layout(layoutPath);
    }

    private List<(string Key, TilePlacement Position)> Layout(string layoutPath)
    {
        var layout = new List<(string Key, TilePlacement Position)>();
        foreach (var line in File.ReadAllLines(layoutPath).Where(line => line.Trim().Length > 0))
        {
            var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var count = words.Length;
            if (count < 5 || words[count - 4] != "x" || words[count - 2] != "y"
                || int.TryParse(words[count - 3], out var x) is false || int.TryParse(words[count - 1], out var y) is false)
            {
                throw new InvalidDataException($"{Path.GetFileName(layoutPath)} line \"{line}\" is not \"KEY x X y Y\"");
            }

            layout.Add((string.Join(' ', words[..(count - 4)]), new TilePlacement(x, y)));
        }

        return layout;
    }

    private List<(string Key, byte[] Indices)> Tiles(string path, List<(string Key, TilePlacement Position)> layout)
    {
        var png = new IndexedPngReader().Read(path);
        var tiles = new List<(string Key, byte[] Indices)>();
        foreach (var (key, position) in layout)
        {
            if (position.X < 0 || position.Y < 0 || position.X + TileSize > png.Width || position.Y + TileSize > png.Height)
            {
                throw new InvalidDataException(
                    $"smaller than its layout ({png.Width} x {png.Height} pixels, tile {key} at x {position.X} y {position.Y} needs {position.X + TileSize} x {position.Y + TileSize})");
            }

            var indices = new byte[TileSize * TileSize];
            for (var row = 0; row < TileSize; row++)
            {
                for (var column = 0; column < TileSize; column++)
                {
                    var index = png.Indices[(position.Y + row) * png.Width + position.X + column];
                    if (index > HighestIndex)
                    {
                        throw new InvalidDataException(
                            $"index {index} above {HighestIndex} in tile {key} at x {position.X + column} y {position.Y + row}");
                    }

                    indices[row * TileSize + column] = index;
                }
            }

            tiles.Add((key, indices));
        }

        return tiles;
    }
}
