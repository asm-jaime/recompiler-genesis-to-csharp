using System.Security.Cryptography;
using System.Text;
using GenesisRecompiler.Runtime.Video;

namespace GenesisRecompiler.Host;

public sealed class ResourceExtractor
{
    private const int TilesPerRow = 16;
    private const int TileSize = 8;
    private const int BytesPerTile = 32;
    private const int BytesPerTileRow = 4;
    private const int TileOrderIncrement = 2;
    private const string IndexFile = "resources.txt";

    public ResourceExtraction Write(VideoUploadRecorder recorder, string folder)
    {
        var indexPath = Path.Combine(folder, IndexFile);
        var listed = Listed(indexPath);
        var graphicsWritten = 0;
        var graphicsPresent = 0;
        var palettesWritten = 0;
        var palettesPresent = 0;
        var notTiles = 0;
        var indexLines = new List<string>();
        foreach (var record in recorder.DrawnUploads())
        {
            if (InTileOrder(record) is false)
            {
                notTiles++;
                continue;
            }

            var name = record.Name!;
            var paletteName = PaletteName(record.PaletteColors);
            if (WriteGraphic(record, Path.Combine(folder, "graphics", $"{name}.png")))
            {
                graphicsWritten++;
            }
            else
            {
                graphicsPresent++;
            }

            if (WritePalette(record.PaletteColors, Path.Combine(folder, "palettes", $"{paletteName}.txt")))
            {
                palettesWritten++;
            }
            else
            {
                palettesPresent++;
            }

            var upload = record.Upload;
            if (listed.Contains(name))
            {
                continue;
            }

            indexLines.Add($"{name} kind={upload.Kind} vram={upload.Destination:X4} bytes={record.Content.Count:X4} "
                + $"tiles={Tiles(record)} frame={record.FirstFrame} palette={paletteName} line={record.PaletteLine}");
        }

        var composedTiles = 0;
        var composedSheets = 0;
        var newTiles = recorder.ComposedTiles().Where(tile => listed.Contains(tile.Name) is false);
        foreach (var sheet in newTiles.GroupBy(tile => string.Join(",", tile.PaletteColors)))
        {
            var tiles = sheet.ToList();
            var paletteName = PaletteName(tiles[0].PaletteColors);
            var sheetName = "composed-" + Convert.ToHexString(SHA1.HashData(Encoding.ASCII.GetBytes(string.Join(",", tiles.Select(tile => tile.Name)))))[..8];
            WriteSheet(tiles, Path.Combine(folder, "graphics", $"{sheetName}.png"));
            if (WritePalette(tiles[0].PaletteColors, Path.Combine(folder, "palettes", $"{paletteName}.txt")))
            {
                palettesWritten++;
            }
            else
            {
                palettesPresent++;
            }

            indexLines.Add($"{sheetName} kind=Composed tiles={tiles.Count} frame={tiles[0].FirstFrame} palette={paletteName} line={tiles[0].PaletteLine}");
            indexLines.AddRange(tiles.Select((tile, position) =>
                $"{tile.Name} sheet={sheetName} index={position} frame={tile.FirstFrame} palette={paletteName} line={tile.PaletteLine}"));
            composedTiles += tiles.Count;
            composedSheets++;
        }

        AppendIndex(indexPath, indexLines);
        return new ResourceExtraction(graphicsWritten, graphicsPresent, composedTiles, composedSheets, palettesWritten, palettesPresent, notTiles,
            recorder.MixedTileDraws, recorder.UnknownTileDraws, recorder.FilledTileDraws);
    }

    private bool InTileOrder(VideoUploadRecord record)
    {
        var upload = record.Upload;
        return upload.Kind is VideoUploadKind.DataPort or VideoUploadKind.BusDma
            && upload.Target is VideoTarget.Vram
            && upload.Increment == TileOrderIncrement
            && (upload.Destination & 1) == 0
            && record.Name is not null;
    }

    private int Phase(VideoUploadRecord record)
    {
        return record.Upload.Destination & (BytesPerTile - 1);
    }

    private int Tiles(VideoUploadRecord record)
    {
        return (Phase(record) + record.Content.Count + BytesPerTile - 1) / BytesPerTile;
    }

    private bool WriteGraphic(VideoUploadRecord record, string path)
    {
        if (File.Exists(path))
        {
            return false;
        }

        var positions = Layout(Tiles(record), record.Placements);
        var width = positions.Values.Max(position => position.X) + TileSize;
        var height = positions.Values.Max(position => position.Y) + TileSize;
        var indices = new byte[width * height];
        var phase = Phase(record);
        foreach (var (tile, position) in positions)
        {
            for (var row = 0; row < TileSize; row++)
            {
                for (var column = 0; column < TileSize; column++)
                {
                    var offset = tile * BytesPerTile + row * BytesPerTileRow + column / 2 - phase;
                    if (offset < 0 || offset >= record.Content.Count)
                    {
                        continue;
                    }

                    var shift = (column & 1) switch { 0 => 4, _ => 0 };
                    indices[(position.Y + row) * width + position.X + column] = (byte)((record.Content[offset] >> shift) & 15);
                }
            }
        }

        new IndexedPngWriter().Write(path, width, height, indices, record.PaletteColors);
        if (record.Placements.Count > 0)
        {
            File.WriteAllLines(Path.ChangeExtension(path, ".layout.txt"),
                positions.OrderBy(pair => pair.Key).Select(pair => $"tile {pair.Key} x {pair.Value.X} y {pair.Value.Y}"));
        }

        return true;
    }

    private Dictionary<int, TilePlacement> Layout(int tiles, IReadOnlyDictionary<int, TilePlacement> placements)
    {
        var placed = new Dictionary<int, TilePlacement>();
        var accepted = placements.Where(pair => pair.Key >= 0 && pair.Key < tiles).OrderBy(pair => pair.Key).ToList();
        foreach (var (tile, placement) in accepted)
        {
            var overlaps = placed.Values.Any(other => Math.Abs(other.X - placement.X) < TileSize && Math.Abs(other.Y - placement.Y) < TileSize);
            if (overlaps is false)
            {
                placed[tile] = placement;
            }
        }

        var positions = new Dictionary<int, TilePlacement>();
        var stripTop = 0;
        if (placed.Count > 0)
        {
            var left = placed.Values.Min(position => position.X);
            var top = placed.Values.Min(position => position.Y);
            foreach (var (tile, placement) in placed)
            {
                positions[tile] = new TilePlacement(placement.X - left, placement.Y - top);
            }

            stripTop = (positions.Values.Max(position => position.Y) + TileSize * 2 - 1) / TileSize * TileSize;
        }

        var strip = 0;
        for (var tile = 0; tile < tiles; tile++)
        {
            if (positions.ContainsKey(tile))
            {
                continue;
            }

            positions[tile] = new TilePlacement(strip % TilesPerRow * TileSize, stripTop + strip / TilesPerRow * TileSize);
            strip++;
        }

        return positions;
    }

    private void WriteSheet(List<ComposedTile> tiles, string path)
    {
        if (File.Exists(path))
        {
            return;
        }

        var placements = Enumerable.Range(0, tiles.Count).ToDictionary(index => index, index => tiles[index].Placement);
        var positions = Layout(tiles.Count, placements);
        var width = positions.Values.Max(position => position.X) + TileSize;
        var height = positions.Values.Max(position => position.Y) + TileSize;
        var indices = new byte[width * height];
        foreach (var (tile, position) in positions)
        {
            for (var row = 0; row < TileSize; row++)
            {
                for (var column = 0; column < TileSize; column++)
                {
                    var shift = (column & 1) switch { 0 => 4, _ => 0 };
                    indices[(position.Y + row) * width + position.X + column] = (byte)((tiles[tile].Bytes[row * BytesPerTileRow + column / 2] >> shift) & 15);
                }
            }
        }

        new IndexedPngWriter().Write(path, width, height, indices, tiles[0].PaletteColors);
        File.WriteAllLines(Path.ChangeExtension(path, ".layout.txt"),
            positions.OrderBy(pair => pair.Key).Select(pair => $"{tiles[pair.Key].Name} x {pair.Value.X} y {pair.Value.Y}"));
    }

    private bool WritePalette(int[] colors, string path)
    {
        if (File.Exists(path))
        {
            return false;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllLines(path, PaletteLines(colors));
        return true;
    }

    private string PaletteName(int[] colors)
    {
        return "palette-" + Convert.ToHexString(SHA1.HashData(Encoding.ASCII.GetBytes(string.Join(",", PaletteLines(colors)))))[..8];
    }

    private IEnumerable<string> PaletteLines(int[] colors)
    {
        return colors.Select(color => $"#{color:X6}");
    }

    private HashSet<string> Listed(string path)
    {
        var listed = new HashSet<string>();
        if (File.Exists(path))
        {
            foreach (var line in File.ReadAllLines(path))
            {
                listed.Add(line.Split(' ')[0]);
            }
        }

        return listed;
    }

    private void AppendIndex(string path, List<string> lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.AppendAllLines(path, lines);
    }
}
