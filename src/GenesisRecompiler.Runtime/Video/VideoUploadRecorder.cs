using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace GenesisRecompiler.Runtime.Video;

public sealed class VideoUploadRecorder : IVideoMemory
{
    private const int CartridgeEnd = 0x400000;
    private const int VramSize = 0x10000;
    private const int ColorsPerLine = 16;
    private const int TileCount = 2048;
    private const int BytesPerTile = 32;
    private const int CellSize = 8;
    private const int ActiveHeight = 224;
    private const int WindowRows = 28;
    private const int NoUpload = 0;
    private const int PaletteLines = 4;
    private const long DistinctColourWeight = 100000;
    private readonly VideoMemory memory;
    private readonly List<VideoUploadRecord?> slots = [null];
    private readonly Stack<int> freeSlots = new();
    private readonly Dictionary<string, VideoUploadRecord> named = [];
    private readonly int[] vramSlot = new int[VramSize];
    private readonly int[] vramOffset = new int[VramSize];
    private readonly int[][] framePalettes = new int[PaletteLines][];
    private readonly long[] frameScores = new long[PaletteLines];
    private readonly long[] tileMarked = new long[TileCount];
    private readonly Dictionary<string, ComposedTile> composed = [];
    private VideoUploadRecord? current;

    public VideoUploadRecorder(VideoMemory memory)
    {
        this.memory = memory;
    }

    public Action<int>? TileChanged { get; set; }
    public long MixedTileDraws { get; private set; }
    public long UnknownTileDraws { get; private set; }
    public long FilledTileDraws { get; private set; }

    public IReadOnlyList<ComposedTile> ComposedTiles()
    {
        return composed.Values.OrderBy(tile => tile.FirstFrame).ToList();
    }

    public IReadOnlyList<VideoUploadRecord> DrawnUploads()
    {
        EndCurrent();
        return named.Values.Where(record => record.Drawn).OrderBy(record => record.FirstFrame).ToList();
    }

    public VideoOrigin VramOrigin(int address)
    {
        EndCurrent();
        var record = slots[vramSlot[address]];
        if (record is null)
        {
            return new VideoOrigin("", 0);
        }
        return new VideoOrigin(record.Name ?? "", vramOffset[address]);
    }

    public TileOrigin? OriginOfTile(int tile)
    {
        var first = tile * BytesPerTile;
        var slot = MajorityOwner(first, out var ownerBase);
        if (slot == NoUpload)
        {
            return null;
        }
        var record = slots[slot]!;
        var start = ownerBase + record.Phase;
        if (record.Ended is false || record.InTileOrder is false || ownerBase < 0 || start % BytesPerTile != 0
            || ownerBase + BytesPerTile > record.Content.Count)
        {
            return null;
        }
        for (var index = 0; index < BytesPerTile; index++)
        {
            if (memory.Vram[first + index] != record.Content[ownerBase + index])
            {
                return null;
            }
        }
        return new TileOrigin(record.Name!, start / BytesPerTile);
    }

    public string ContentName(int tile)
    {
        return "tile-" + Convert.ToHexString(SHA1.HashData(memory.Vram.AsSpan(tile * BytesPerTile, BytesPerTile)))[..8];
    }

    public void BeginUpload(VideoUpload upload)
    {
        if (current is not null && current.Upload == upload)
        {
            return;
        }
        EndCurrent();
        var slot = slots.Count;
        if (freeSlots.Count > 0)
        {
            slot = freeSlots.Pop();
        }
        else
        {
            slots.Add(null);
        }
        current = new VideoUploadRecord(upload, slot);
        slots[slot] = current;
    }

    public void WriteVram(int address, byte value)
    {
        memory.WriteVram(address, value);
        if (current is null)
        {
            SetVram(address, NoUpload, 0);
            return;
        }
        current.Content.Add(value);
        current.VramAddresses.Add(address);
        SetVram(address, current.Slot, current.Content.Count - 1);
    }

    public void CopyVram(int destination, int source)
    {
        memory.CopyVram(destination, source);
        SetVram(destination, vramSlot[source], vramOffset[source]);
    }

    public void WriteMode4Vram(int address, byte value)
    {
        memory.WriteMode4Vram(address, value);
        SetVram(address, NoUpload, 0);
    }

    public byte ReadVram(int address)
    {
        return memory.ReadVram(address);
    }

    public void WriteCram(int address, ushort packed)
    {
        memory.WriteCram(address, packed);
        if (current is not null)
        {
            current.Content.Add((byte)(packed >> 8));
            current.Content.Add((byte)packed);
        }
    }

    public ushort ReadCram(int address)
    {
        return memory.ReadCram(address);
    }

    public void WriteVsram(int address, ushort value)
    {
        memory.WriteVsram(address, value);
        if (current is not null)
        {
            current.Content.Add((byte)(value >> 8));
            current.Content.Add((byte)value);
        }
    }

    public ushort ReadVsram(int address)
    {
        return memory.ReadVsram(address);
    }

    public void WriteRegister(int register, byte value)
    {
        memory.WriteRegister(register, value);
    }

    public byte ReadRegister(int register)
    {
        return memory.ReadRegister(register);
    }

    public void MarkDrawn(VideoScene scene, long frame)
    {
        var registers = scene.Registers;
        if (registers.DisplayEnabled is false || registers.Mode5 is false)
        {
            return;
        }
        for (var line = 0; line < PaletteLines; line++)
        {
            framePalettes[line] = Enumerable.Range(0, ColorsPerLine).Select(index => scene.Palettes.Rgb(line, index, ColorIntensity.Normal)).ToArray();
            frameScores[line] = framePalettes[line].Distinct().Count() * DistinctColourWeight
                + framePalettes[line].Sum(colour => ((colour >> 16) & 0xFF) + ((colour >> 8) & 0xFF) + (colour & 0xFF));
        }
        MarkPlanes(scene, frame);
        MarkWindow(scene, frame);
        MarkSprites(scene, frame);
    }

    private void MarkPlanes(VideoScene scene, long frame)
    {
        var registers = scene.Registers;
        var width = registers.DisplayWidth;
        var columnMask = registers.PlaneColumns * CellSize - 1;
        var rowMask = registers.PlaneRows * CellSize - 1;
        foreach (var plane in new[] { scene.PlaneA, scene.PlaneB })
        {
            var planeA = plane.Kind is NameTableKind.PlaneA;
            for (var line = 0; line < ActiveHeight; line++)
            {
                var scroll = scene.HorizontalScroll.Line(line);
                var horizontal = scroll.PlaneB;
                if (planeA)
                {
                    horizontal = scroll.PlaneA;
                }
                for (var column = 0; column <= width; column += CellSize)
                {
                    var screenColumn = Math.Min(column, width - 1);
                    var vertical = VerticalScroll(scene, planeA, screenColumn, horizontal);
                    var sourceColumn = (screenColumn - horizontal) & columnMask;
                    var sourceLine = (line + vertical) & rowMask;
                    var cell = plane.Cell(sourceColumn / CellSize, sourceLine / CellSize);
                    var placement = new TilePlacement(screenColumn - (sourceColumn & (CellSize - 1)), line - (sourceLine & (CellSize - 1)));
                    Mark(cell.Tile, cell.PaletteLine, frame, placement);
                }
            }
        }
    }

    private int VerticalScroll(VideoScene scene, bool planeA, int screenColumn, int horizontal)
    {
        var scrollColumn = 0;
        if (scene.Registers.ColumnVerticalScroll)
        {
            scrollColumn = Math.Max(0, (screenColumn - (horizontal & 15)) >> 4);
        }
        var scroll = scene.VerticalScroll.Column(scrollColumn);
        if (planeA)
        {
            return scroll.PlaneA;
        }
        return scroll.PlaneB;
    }

    private void MarkWindow(VideoScene scene, long frame)
    {
        var registers = scene.Registers;
        for (var row = 0; row < WindowRows; row++)
        {
            for (var column = 0; column < registers.DisplayWidth / CellSize; column++)
            {
                var inside = (column * CellSize >= registers.WindowColumn * 16) == registers.WindowRight
                    || (row * CellSize >= registers.WindowRow * CellSize) == registers.WindowDown;
                if (inside)
                {
                    var cell = scene.Window.Cell(column, row);
                    Mark(cell.Tile, cell.PaletteLine, frame, new TilePlacement(column * CellSize, row * CellSize));
                }
            }
        }
    }

    private void MarkSprites(VideoScene scene, long frame)
    {
        var width = scene.Registers.DisplayWidth;
        var linkLimit = width / 4;
        var link = 0;
        for (var visited = 0; visited < linkLimit; visited++)
        {
            var entry = scene.Sprites.Entry(link);
            var onScreen = entry.ScreenY + entry.HeightCells * CellSize > 0 && entry.ScreenY < ActiveHeight
                && entry.ScreenX + entry.WidthCells * CellSize > 0 && entry.ScreenX < width;
            if (onScreen)
            {
                for (var cellColumn = 0; cellColumn < entry.WidthCells; cellColumn++)
                {
                    for (var cellRow = 0; cellRow < entry.HeightCells; cellRow++)
                    {
                        var tile = (entry.Attribute.Tile + cellColumn * entry.HeightCells + cellRow) & (TileCount - 1);
                        var placement = new TilePlacement(entry.ScreenX + cellColumn * CellSize, entry.ScreenY + cellRow * CellSize);
                        Mark(tile, entry.Attribute.PaletteLine, frame, placement);
                    }
                }
            }
            link = entry.Link;
            if (link == 0 || link >= linkLimit)
            {
                break;
            }
        }
    }

    private void Mark(int tile, int paletteLine, long frame, TilePlacement placement)
    {
        if (tileMarked[tile] == frame)
        {
            return;
        }
        tileMarked[tile] = frame;
        var first = tile * BytesPerTile;
        if (FilledTile(first))
        {
            FilledTileDraws++;
            return;
        }
        var slot = MajorityOwner(first, out var ownerBase);
        if (slot != NoUpload)
        {
            var record = slots[slot]!;
            MarkUpload(record, paletteLine, frame);
            Place(record, (ownerBase + (record.Upload.Destination & (BytesPerTile - 1))) / BytesPerTile, frame, placement);
            return;
        }
        if (Enumerable.Range(first, BytesPerTile).All(address => vramSlot[address] == NoUpload))
        {
            UnknownTileDraws++;
            return;
        }
        MixedTileDraws++;
        Compose(first, paletteLine, frame, placement);
    }

    private void MarkUpload(VideoUploadRecord record, int paletteLine, long frame)
    {
        if (record.Drawn is false)
        {
            record.Drawn = true;
            record.FirstFrame = frame;
            record.PaletteScore = -1;
        }
        if (frameScores[paletteLine] > record.PaletteScore)
        {
            record.PaletteLine = paletteLine;
            record.PaletteColors = framePalettes[paletteLine];
            record.PaletteScore = frameScores[paletteLine];
        }
    }

    private void Place(VideoUploadRecord record, int tileIndex, long frame, TilePlacement placement)
    {
        if (record.LayoutFrame == 0)
        {
            record.LayoutFrame = frame;
        }
        if (record.LayoutFrame == frame)
        {
            record.Placements.TryAdd(tileIndex, placement);
        }
    }

    private void Compose(int first, int paletteLine, long frame, TilePlacement placement)
    {
        var bytes = memory.Vram.AsSpan(first, BytesPerTile);
        var name = ContentName(first / BytesPerTile);
        if (composed.TryGetValue(name, out var tile) is false)
        {
            tile = new ComposedTile(name, bytes.ToArray(), frame, placement);
            composed[name] = tile;
        }
        if (frameScores[paletteLine] > tile.PaletteScore)
        {
            tile.PaletteLine = paletteLine;
            tile.PaletteColors = framePalettes[paletteLine];
            tile.PaletteScore = frameScores[paletteLine];
        }
    }

    private int MajorityOwner(int first, out int ownerBase)
    {
        var owner = NoUpload;
        ownerBase = 0;
        var ownedBytes = 0;
        var knownBytes = 0;
        for (var index = 0; index < BytesPerTile; index++)
        {
            var slot = vramSlot[first + index];
            if (slot == NoUpload)
            {
                continue;
            }
            knownBytes++;
            var offsetBase = vramOffset[first + index] - index;
            if (ownedBytes == 0)
            {
                owner = slot;
                ownerBase = offsetBase;
            }
            if (slot == owner && offsetBase == ownerBase)
            {
                ownedBytes++;
            }
            else
            {
                ownedBytes--;
            }
        }
        if (knownBytes == 0)
        {
            return NoUpload;
        }
        var count = 0;
        for (var index = 0; index < BytesPerTile; index++)
        {
            if (vramSlot[first + index] == owner && vramOffset[first + index] - index == ownerBase)
            {
                count++;
            }
        }
        if (count * 2 <= BytesPerTile)
        {
            return NoUpload;
        }
        return owner;
    }

    private bool FilledTile(int first)
    {
        var slot = vramSlot[first];
        var sameUpload = true;
        var allFills = true;
        for (var index = 0; index < BytesPerTile; index++)
        {
            var byteSlot = vramSlot[first + index];
            if (byteSlot == NoUpload)
            {
                return false;
            }
            sameUpload = sameUpload && byteSlot == slot;
            allFills = allFills && slots[byteSlot]!.Upload.Kind is VideoUploadKind.Fill;
        }
        if (allFills)
        {
            return true;
        }
        return sameUpload && slots[slot]!.Content.Count < BytesPerTile;
    }

    private void EndCurrent()
    {
        if (current is null)
        {
            return;
        }
        var record = current;
        current = null;
        record.Ended = true;
        record.Name = NameOf(record);
        if (record.Name is not null && named.TryGetValue(record.Name, out var canonical))
        {
            Merge(record, canonical);
        }
        else if (record.Name is not null)
        {
            named[record.Name] = record;
        }
        if (TileChanged is not null)
        {
            var changed = -1;
            foreach (var address in record.VramAddresses)
            {
                if (address / BytesPerTile != changed)
                {
                    changed = address / BytesPerTile;
                    TileChanged(changed);
                }
            }
        }
        record.VramAddresses.Clear();
        FreeWhenUnused(record);
    }

    private void Merge(VideoUploadRecord record, VideoUploadRecord canonical)
    {
        if (record.Drawn && canonical.Drawn is false)
        {
            canonical.TakeDrawing(record);
        }
        else if (record.Drawn && record.PaletteScore > canonical.PaletteScore)
        {
            canonical.PaletteLine = record.PaletteLine;
            canonical.PaletteColors = record.PaletteColors;
            canonical.PaletteScore = record.PaletteScore;
        }
        record.Drawn = false;
        foreach (var address in record.VramAddresses)
        {
            if (vramSlot[address] == record.Slot)
            {
                SetVram(address, canonical.Slot, vramOffset[address]);
            }
        }
    }

    private string? NameOf(VideoUploadRecord record)
    {
        var content = record.Content;
        if (content.Count == 0)
        {
            return null;
        }
        return record.Upload.Kind switch
        {
            VideoUploadKind.BusDma when record.Upload.Source < CartridgeEnd => $"rom-{record.Upload.Source:X6}-{content.Count:X4}",
            VideoUploadKind.BusDma or VideoUploadKind.DataPort => "ram-" + Convert.ToHexString(SHA1.HashData(CollectionsMarshal.AsSpan(content)))[..8],
            VideoUploadKind.Fill => $"fill-{content[0]:X2}",
            _ => null
        };
    }

    private void SetVram(int address, int slot, int offset)
    {
        var previous = vramSlot[address];
        vramSlot[address] = slot;
        vramOffset[address] = offset;
        TileChanged?.Invoke(address / BytesPerTile);
        Retain(slot);
        Release(previous);
    }

    private void Retain(int slot)
    {
        if (slot != NoUpload)
        {
            slots[slot]!.References++;
        }
    }

    private void Release(int slot)
    {
        if (slot == NoUpload)
        {
            return;
        }
        var record = slots[slot]!;
        record.References--;
        FreeWhenUnused(record);
    }

    private void FreeWhenUnused(VideoUploadRecord record)
    {
        if (record.References > 0 || record.Ended is false || record.Drawn || slots[record.Slot] != record)
        {
            return;
        }
        if (record.Name is not null && named.TryGetValue(record.Name, out var canonical) && canonical == record)
        {
            named.Remove(record.Name);
        }
        slots[record.Slot] = null;
        freeSlots.Push(record.Slot);
    }
}
