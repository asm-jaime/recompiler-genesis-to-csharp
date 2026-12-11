using System.Security.Cryptography;
using FluentAssertions;
using GenesisRecompiler.Host;
using GenesisRecompiler.Runtime.Hardware;
using GenesisRecompiler.Runtime.Video;
using GenesisRecompiler.Tests.Programs;

namespace GenesisRecompiler.Tests;

public sealed class ResourceLoadingTests
{
    private const int Frames = 3;
    private const int TileCount = 8;
    private const int PlaneATable = 0xC000;
    private const int PlaneBTable = 0xE000;
    private const int SpriteTable = 0xF000;
    private const int PlaneColumns = 64;
    private const int BackdropIndex = 0x0F;
    private const int ComposedTile = 9;
    private readonly string folder = Path.Combine(Path.GetTempPath(), $"resources-{Guid.NewGuid():N}");

    [TearDown]
    public void RemoveFolder()
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, true);
        }
    }

    [Test]
    public void resource_loading_should_draw_the_same_frames_from_unchanged_extracted_graphics()
    {
        // Arrange
        var rom = Scene().Build();
        var original = Run(rom, Frames, _ => { });
        Extract(rom);

        // Act
        var loading = new ResourceLoader().Load(folder);
        ReplacedPatterns? replaced = null;
        var loaded = Run(rom, Frames, console => replaced = console.DrawArtwork(loading.Artwork));

        // Assert
        (loading.Graphics, loading.ComposedTiles, loading.Refusals.Count).Should().Be((1, 1, 0));
        loaded.Frames.Should().Equal(original.Frames);
        replaced!.ReplacedPixels.Should().BeGreaterThan(0);
    }

    [Test]
    public void resource_loading_should_draw_an_edited_tile_with_the_palette_line_the_game_selects()
    {
        // Arrange
        Func<VideoPortProgram, VideoPortProgram> fade = program => program.WaitFrames(2).CramWrite(0x20 + 5 * 2).Data(0x0EEE);
        var rom = Scene(fade).Build();
        var romWithEditedBytes = Scene(fade, (tile, column, row) => tile switch { 1 => 5, _ => TileColor(tile, column, row) }).Build();
        var expected = Run(romWithEditedBytes, 5, _ => { });
        Extract(rom);
        EditGraphicTile(0, (_, _, _) => 5);
        var loading = new ResourceLoader().Load(folder);
        var colours = new List<(int LineOne, int LineTwo)>();

        // Act
        var loaded = Run(rom, 5, console => console.DrawArtwork(loading.Artwork), console => colours.Add((Pixel(console, 3, 4), Pixel(console, 8 + 3, 4))));

        // Assert
        loaded.Frames.Should().Equal(expected.Frames);
        colours.Select(frame => frame.LineOne).Distinct().Should().HaveCount(2);
        colours.Should().AllSatisfy(frame => frame.LineOne.Should().NotBe(frame.LineTwo));
        colours[^1].Should().Be((loaded.Console.Video.Palettes.Rgb(1, 5, ColorIntensity.Normal), loaded.Console.Video.Palettes.Rgb(2, 5, ColorIntensity.Normal)));
    }

    [Test]
    public void resource_loading_should_draw_the_original_bytes_when_the_slot_is_written_again()
    {
        // Arrange
        var rewritten = Enumerable.Range(0, 16).Select(word => (ushort)(0x1357 + word * 0x1111)).ToArray();
        var rom = Scene(program => program.WaitFrames(2)
            .VramWrite(0x20).Data(rewritten)
            .VramWrite(0x40).Data(0x9999)
            .Register(15, 0x01).Register(19, 32).Register(20, 0).Register(21, 0x00).Register(22, 0x80).Register(23, 0xC0)
            .Control(0x0060).Control(0x00C0)
            .Register(19, 31).Register(20, 0).Register(23, 0x80)
            .Control(0x4100).Control(0x0080).Data(0x4400)
            .Register(15, 0x02)).Build();
        var original = Run(rom, 5, _ => { });
        Extract(rom, 2);
        foreach (var tile in Enumerable.Range(0, TileCount))
        {
            EditGraphicTile(tile, (_, _, _) => 11);
        }
        var loading = new ResourceLoader().Load(folder);

        // Act
        var loaded = Run(rom, 5, console => console.DrawArtwork(loading.Artwork));

        // Assert
        loaded.Frames[0].Should().NotBe(original.Frames[0]);
        var console = loaded.Console;
        foreach (var tile in new[] { 1, 2, 3, 8 })
        {
            Enumerable.Range(0, 64).Select(pixel => console.Renderer.Patterns.Pixel(tile, pixel % 8, pixel / 8))
                .Should().Equal(Enumerable.Range(0, 64).Select(pixel => console.Video.Patterns.Pixel(tile, pixel % 8, pixel / 8)), $"tile {tile} was written again");
        }
        (console.Video.Patterns.Pixel(3, 7, 7), console.Video.Patterns.Pixel(8, 7, 7)).Should().Be((0, 4));
        console.Renderer.Patterns.Pixel(4, 0, 0).Should().Be(11);
        loaded.Frames[4].Should().NotBe(original.Frames[4]);
    }

    [Test]
    public void resource_loading_should_show_the_lower_layer_where_an_edited_tile_is_transparent()
    {
        // Arrange
        var rom = Scene().Build();
        var original = Run(rom, Frames, _ => { });
        Extract(rom);
        var transparent = Run(rom, Frames, console => console.DrawArtwork(new PatternArtwork()));
        EditGraphicTile(0, (_, _, _) => 0);
        EditGraphicTile(1, (_, _, _) => 0);
        EditGraphicTile(3, (_, _, _) => 0);
        var loading = new ResourceLoader().Load(folder);

        // Act
        var loaded = Run(rom, Frames, console => console.DrawArtwork(loading.Artwork)).Console;

        // Assert
        transparent.Frames.Should().Equal(original.Frames);
        var backdrop = loaded.Video.Palettes.Rgb(0, BackdropIndex, ColorIntensity.Normal);
        Pixel(loaded, 2, 2).Should().Be(backdrop, "plane A tile 1 over nothing shows the backdrop");
        var planeB = loaded.Video.Palettes.Rgb(2, TileColor(3, 3, 2), ColorIntensity.Normal);
        Pixel(loaded, 16 + 3, 2).Should().Be(planeB, "plane A tile 2 over plane B tile 3 shows plane B");
        var planeA = loaded.Video.Palettes.Rgb(1, 6, ColorIntensity.Normal);
        Pixel(loaded, 80 + 3, 16 + 3).Should().Be(planeA, "sprite tile 4 over plane A shows plane A");
    }

    [Test]
    public void resource_loading_should_replace_a_composed_tile_by_its_content()
    {
        // Arrange
        var rom = Scene().Build();
        Extract(rom);
        var tileLine = File.ReadAllLines(Path.Combine(folder, "resources.txt")).Single(line => line.StartsWith("tile-"));
        var sheet = tileLine.Split(' ').Single(word => word.StartsWith("sheet=")).Split('=')[1];
        var path = Path.Combine(folder, "graphics", $"{sheet}.png");
        var png = new IndexedPngReader().Read(path);
        new IndexedPngWriter().Write(path, png.Width, png.Height, png.Indices.Select(_ => (byte)7).ToArray(), png.Palette);
        var loading = new ResourceLoader().Load(folder);

        // Act
        var loaded = Run(rom, Frames, console => console.DrawArtwork(loading.Artwork)).Console;

        // Assert
        loaded.Renderer.Patterns.Pixel(ComposedTile, 4, 4).Should().Be(7);
        Pixel(loaded, 4 * 8 + 4, 4).Should().Be(loaded.Video.Palettes.Rgb(1, 7, ColorIntensity.Normal));
    }

    [Test]
    public void resource_loading_should_replace_the_tiles_of_an_assembled_sprite()
    {
        // Arrange
        var tileBytes = Enumerable.Range(0, 4).SelectMany(tile => Enumerable.Repeat((byte)(0x11 * (tile + 1)), 32)).ToArray();
        var rom = new VideoPortProgram()
            .Register(0, 0x04).Register(1, 0x04).Register(2, 0x30).Register(4, 0x07).Register(5, 0x78)
            .Register(12, 0x81).Register(13, 0x2F).Register(15, 0x02).Register(16, 0x01)
            .CramWrite(0x20).Data(Colours())
            .VramWrite(0x20).Data(Words(tileBytes))
            .VramWrite(SpriteTable).Data(0x0090, 0x0500, 0x2001, 0x00A0)
            .Register(1, 0x44)
            .Build();
        Extract(rom);
        var name = "ram-" + Convert.ToHexString(SHA1.HashData(tileBytes))[..8];
        var path = Path.Combine(folder, "graphics", $"{name}.png");
        var png = new IndexedPngReader().Read(path);
        var indices = png.Indices.ToArray();
        for (var row = 0; row < 8; row++)
        {
            for (var column = 8; column < 16; column++)
            {
                indices[row * png.Width + column] = 9;
            }
        }
        new IndexedPngWriter().Write(path, png.Width, png.Height, indices, png.Palette);
        var loading = new ResourceLoader().Load(folder);

        // Act
        var loaded = Run(rom, Frames, console => console.DrawArtwork(loading.Artwork)).Console;

        // Assert
        var line = loaded.Video.Palettes;
        new[] { Pixel(loaded, 32 + 1, 16 + 1), Pixel(loaded, 32 + 1, 16 + 9), Pixel(loaded, 32 + 9, 16 + 1), Pixel(loaded, 32 + 9, 16 + 9) }
            .Should().Equal(line.Rgb(1, 1, ColorIntensity.Normal), line.Rgb(1, 2, ColorIntensity.Normal), line.Rgb(1, 9, ColorIntensity.Normal), line.Rgb(1, 4, ColorIntensity.Normal));
    }

    [Test]
    public void resource_loading_should_refuse_a_file_that_is_not_indexed_and_load_the_rest()
    {
        // Arrange
        var rom = Scene().Build();
        Extract(rom);
        var graphic = Path.Combine(folder, "graphics", $"{GraphicName()}.png");
        new PngWriter().Write(new GenesisFrame(128, 64, new byte[128 * 64 * 3]), graphic);

        // Act
        var loading = new ResourceLoader().Load(folder);

        // Assert
        (loading.Graphics, loading.ComposedTiles).Should().Be((0, 1));
        loading.Refusals.Should().ContainSingle().Which.Should().Be(
            $"graphics/{GraphicName()}.png refused: not indexed (PNG colour type 2, RGB); see resources.howto/howto.change-png-resource.txt");
        loading.Report(folder).Should().Be($"resources in {folder}: 0 graphics, 1 composed tiles loaded; 1 files refused");
    }

    [Test]
    public void resource_loading_should_leave_video_memory_as_the_game_wrote_it()
    {
        // Arrange
        var rom = Scene(program => program.WaitFrames(1).VramWrite(0x40).Data(0x1234)).Build();
        var original = Run(rom, Frames, _ => { }).Console;
        Extract(rom);
        foreach (var tile in Enumerable.Range(0, TileCount))
        {
            EditGraphicTile(tile, (_, column, row) => (byte)((column * row) & 15));
        }
        var loading = new ResourceLoader().Load(folder);

        // Act
        var loaded = Run(rom, Frames, console => console.DrawArtwork(loading.Artwork)).Console;

        // Assert
        Enumerable.Range(0, 0x10000).Select(loaded.VideoMemory.ReadVram).Should().Equal(Enumerable.Range(0, 0x10000).Select(original.VideoMemory.ReadVram));
        Enumerable.Range(0, 64).Select(index => loaded.VideoMemory.ReadCram(index * 2)).Should().Equal(Enumerable.Range(0, 64).Select(index => original.VideoMemory.ReadCram(index * 2)));
        Enumerable.Range(0, 40).Select(index => loaded.VideoMemory.ReadVsram(index * 2)).Should().Equal(Enumerable.Range(0, 40).Select(index => original.VideoMemory.ReadVsram(index * 2)));
        Enumerable.Range(0, 24).Select(register => loaded.VideoMemory.ReadRegister(register)).Should().Equal(Enumerable.Range(0, 24).Select(register => original.VideoMemory.ReadRegister(register)));
        loaded.Bus.Ram.Should().Equal(original.Bus.Ram);
        (loaded.Machine.DataRegisters, loaded.Machine.AddressRegisters, loaded.Machine.Status).Should().BeEquivalentTo((original.Machine.DataRegisters, original.Machine.AddressRegisters, original.Machine.Status));
        Pixel(loaded, 9, 2).Should().NotBe(Pixel(original, 9, 2));
    }

    private VideoPortProgram Scene()
    {
        return Scene(program => program);
    }

    private VideoPortProgram Scene(Func<VideoPortProgram, VideoPortProgram> afterDisplay)
    {
        return Scene(afterDisplay, TileColor);
    }

    private VideoPortProgram Scene(Func<VideoPortProgram, VideoPortProgram> afterDisplay, Func<int, int, int, int> tileColor)
    {
        var tiles = TileBytes(tileColor);
        var composed = Enumerable.Range(0, 16).Select(word => (ushort)(0x1100 * (word & 15) + 0x23)).ToArray();
        var program = new VideoPortProgram()
            .Register(0, 0x04).Register(1, 0x14).Register(2, PlaneATable >> 10).Register(3, 0x2C).Register(4, PlaneBTable >> 13)
            .Register(5, SpriteTable >> 9).Register(7, BackdropIndex).Register(11, 0x00).Register(12, 0x81).Register(13, 0x2F)
            .Register(15, 0x02).Register(16, 0x01)
            .CramWrite(0).Data([.. Enumerable.Range(0, 64).Select(PackedColor)])
            .VramWrite(0x20).Data(Words(tiles));
        for (var word = 0; word < 16; word++)
        {
            program.VramWrite(ComposedTile * 32 + word * 2).Data(composed[word]);
        }
        program
            .VramWrite(PlaneATable).Data(Cell(1, 1), Cell(1, 2), Cell(2, 1), 0, Cell(ComposedTile, 1))
            .VramWrite(PlaneATable + (2 * PlaneColumns + 10) * 2).Data(Cell(8, 1), Cell(8, 1))
            .VramWrite(PlaneATable + (3 * PlaneColumns + 10) * 2).Data(Cell(8, 1), Cell(8, 1))
            .VramWrite(PlaneBTable + 2 * 2).Data(Cell(3, 2))
            .VramWrite(SpriteTable).Data(16 + 128, 0x0500, (ushort)Cell(4, 3), 80 + 128)
            .Register(1, 0x54);
        return afterDisplay(program);
    }

    private int TileColor(int tile, int column, int row)
    {
        if (tile == 8)
        {
            return 6;
        }
        return (column + row * 3 + tile) & 15;
    }

    private ushort Cell(int tile, int palette)
    {
        return (ushort)(tile | (palette << 13));
    }

    private ushort PackedColor(int index)
    {
        return (ushort)((((index >> 3) & 7) << 5) | ((index & 7) << 1));
    }

    private ushort[] Colours()
    {
        return Enumerable.Range(0, 16).Select(index => (ushort)(((index & 7) << 1) | (((index >> 1) & 7) << 5) | (((15 - index) & 7) << 9))).ToArray();
    }

    private ushort[] Words(byte[] bytes)
    {
        return Enumerable.Range(0, bytes.Length / 2).Select(index => (ushort)((bytes[index * 2] << 8) | bytes[index * 2 + 1])).ToArray();
    }

    private byte[] TileBytes(Func<int, int, int, int> tileColor)
    {
        return Enumerable.Range(1, TileCount).SelectMany(tile => Enumerable.Range(0, 32)
            .Select(offset => (byte)((tileColor(tile, offset % 4 * 2, offset / 4) << 4) | tileColor(tile, offset % 4 * 2 + 1, offset / 4)))).ToArray();
    }

    private string GraphicName()
    {
        return "ram-" + Convert.ToHexString(SHA1.HashData(TileBytes(TileColor)))[..8];
    }

    private void Extract(byte[] rom, int frames = Frames)
    {
        VideoUploadRecorder? recorder = null;
        new ConsoleProgram().RunFrames(rom, frames, started => recorder = started.RecordUploads());
        new ResourceExtractor().Write(recorder!, folder);
    }

    private void EditGraphicTile(int tile, Func<byte, int, int, byte> edit)
    {
        var path = Path.Combine(folder, "graphics", $"{GraphicName()}.png");
        var png = new IndexedPngReader().Read(path);
        var position = File.ReadAllLines(Path.ChangeExtension(path, ".layout.txt"))
            .Select(line => line.Split(' '))
            .Single(words => words[1] == tile.ToString());
        var left = int.Parse(position[3]);
        var top = int.Parse(position[5]);
        var indices = png.Indices.ToArray();
        for (var row = 0; row < 8; row++)
        {
            for (var column = 0; column < 8; column++)
            {
                var offset = (top + row) * png.Width + left + column;
                indices[offset] = edit(indices[offset], column, row);
            }
        }
        new IndexedPngWriter().Write(path, png.Width, png.Height, indices, png.Palette);
    }

    private (List<string> Frames, GenesisConsole Console) Run(byte[] rom, int frames, Action<GenesisConsole> prepare)
    {
        return Run(rom, frames, prepare, _ => { });
    }

    private (List<string> Frames, GenesisConsole Console) Run(byte[] rom, int frames, Action<GenesisConsole> prepare, Action<GenesisConsole> frameCompleted)
    {
        var hashes = new List<string>();
        var console = new ConsoleProgram().RunFrames(rom, frames, prepare, completed =>
        {
            hashes.Add(Convert.ToHexString(SHA1.HashData(completed.Renderer.Rgb)));
            frameCompleted(completed);
        });
        return (hashes, console);
    }

    private int Pixel(GenesisConsole console, int column, int line)
    {
        var renderer = console.Renderer;
        var offset = (line * renderer.Width + column) * 3;
        return (renderer.Rgb[offset] << 16) | (renderer.Rgb[offset + 1] << 8) | renderer.Rgb[offset + 2];
    }
}
