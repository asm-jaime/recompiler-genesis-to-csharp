using System.Security.Cryptography;
using FluentAssertions;
using GenesisRecompiler.Host;
using GenesisRecompiler.Runtime.Hardware;
using GenesisRecompiler.Runtime.Video;
using GenesisRecompiler.Tests.Programs;

namespace GenesisRecompiler.Tests;

public sealed class ResourceExtractionTests
{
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
    public void resource_extraction_should_write_an_indexed_png_and_palette_for_each_upload_drawn_as_tiles()
    {
        // Arrange
        var (rom, tileBytes) = TwoTilesOnPlaneA();
        VideoUploadRecorder? recorder = null;
        var console = new ConsoleProgram().RunFrames(rom, 2, started => recorder = started.RecordUploads());

        // Act
        new ResourceExtractor().Write(recorder!, folder);

        // Assert
        var name = "ram-" + Convert.ToHexString(SHA1.HashData(tileBytes))[..8];
        var png = new IndexedPngReader().Read(Path.Combine(folder, "graphics", $"{name}.png"));
        var colours = Enumerable.Range(0, 16).Select(index => console.Video.Palettes.Rgb(1, index, ColorIntensity.Normal)).ToArray();
        (png.Width, png.Height, png.BitDepth, png.ColourType).Should().Be((16, 8, 4, 3));
        png.Palette.Should().Equal(colours);
        png.Transparency.Should().Equal(0);
        Enumerable.Range(0, 8).Select(column => (int)png.Indices[3 * 16 + column]).Should().Equal(Enumerable.Range(0, 8).Select(column => (column + 3) & 15));
        Enumerable.Range(8, 8).Select(column => (int)png.Indices[3 * 16 + column]).Should().Equal(Enumerable.Range(0, 8).Select(column => 15 - ((column + 3) & 15)));
        var palettes = Directory.GetFiles(Path.Combine(folder, "palettes"));
        palettes.Should().ContainSingle();
        File.ReadAllLines(palettes[0]).Should().Equal(colours.Select(colour => $"#{colour:X6}"));
        File.ReadAllLines(Path.Combine(folder, "resources.txt")).Should().ContainSingle().Which.Should().StartWith($"{name} kind=DataPort vram=0020 bytes=0040 tiles=2");
    }

    [Test]
    public void resource_extraction_should_keep_a_tile_whose_first_word_is_written_again_after_its_upload()
    {
        // Arrange
        var (rom, tileBytes) = TwoTilesOnPlaneA(program => program.VramWrite(0x20).Data(0x0123).VramWrite(0x40).Data(0xFEDC));
        VideoUploadRecorder? recorder = null;
        new ConsoleProgram().RunFrames(rom, 2, started => recorder = started.RecordUploads());

        // Act
        var extraction = new ResourceExtractor().Write(recorder!, folder);

        // Assert
        var name = "ram-" + Convert.ToHexString(SHA1.HashData(tileBytes))[..8];
        File.Exists(Path.Combine(folder, "graphics", $"{name}.png")).Should().BeTrue();
        (extraction.GraphicsWritten, extraction.MixedTileDraws).Should().Be((1, 0L));
    }

    [Test]
    public void resource_extraction_should_collect_tiles_written_word_by_word_into_a_composed_sheet()
    {
        // Arrange
        var (rom, tileBytes) = TwoTilesOnPlaneA(program =>
        {
            for (var word = 0; word < 16; word++)
            {
                program.VramWrite(0x20 + word * 2).Data((ushort)(0x1100 * (word & 15) + 0x22));
            }
            return program;
        });
        var composed = Enumerable.Range(0, 16).SelectMany(word => new[] { (byte)(0x11 * (word & 15)), (byte)0x22 }).Concat(tileBytes.Skip(32)).ToArray();
        VideoUploadRecorder? recorder = null;
        new ConsoleProgram().RunFrames(rom, 2, started => recorder = started.RecordUploads());

        // Act
        var extraction = new ResourceExtractor().Write(recorder!, folder);

        // Assert
        var tileName = "tile-" + Convert.ToHexString(SHA1.HashData(composed[..32]))[..8];
        var index = File.ReadAllLines(Path.Combine(folder, "resources.txt"));
        var tileLine = index.Should().ContainSingle(line => line.StartsWith(tileName)).Which;
        var sheetName = tileLine.Split(' ').Single(word => word.StartsWith("sheet=")).Split('=')[1];
        var png = new IndexedPngReader().Read(Path.Combine(folder, "graphics", $"{sheetName}.png"));
        (png.Width, png.Height).Should().Be((8, 8));
        png.Indices.Take(8).Select(index => (int)index).Should().Equal(0, 0, 2, 2, 1, 1, 2, 2);
        extraction.ComposedTilesWritten.Should().Be(1);
    }

    [Test]
    public void resource_extraction_should_keep_the_palette_with_the_most_colours_a_graphic_was_drawn_with()
    {
        // Arrange
        var (rom, _) = TwoTilesOnPlaneA(program => program.CramWrite(0x20).Data(new ushort[16]), program => program.WaitFrames(2).CramWrite(0x20).Data(Colours()));
        var (fullRom, _) = TwoTilesOnPlaneA();
        VideoUploadRecorder? recorder = null;
        var full = new ConsoleProgram().RunFrames(fullRom, 2);
        var expected = Enumerable.Range(0, 16).Select(index => full.Video.Palettes.Rgb(1, index, ColorIntensity.Normal)).ToArray();

        // Act
        new ConsoleProgram().RunFrames(rom, 5, started => recorder = started.RecordUploads());
        new ResourceExtractor().Write(recorder!, folder);

        // Assert
        var png = new IndexedPngReader().Read(Directory.GetFiles(Path.Combine(folder, "graphics"), "*.png").Single());
        png.Palette.Should().Equal(expected);
        var paletteName = "palette-" + Convert.ToHexString(SHA1.HashData(System.Text.Encoding.ASCII.GetBytes(string.Join(",", expected.Select(colour => $"#{colour:X6}")))))[..8];
        File.ReadAllLines(Path.Combine(folder, "palettes", $"{paletteName}.txt")).Should().Equal(expected.Select(colour => $"#{colour:X6}"));
    }

    [Test]
    public void resource_extraction_should_assemble_a_sprite_as_it_was_drawn()
    {
        // Arrange
        var tileBytes = Enumerable.Range(0, 4).SelectMany(tile => Enumerable.Repeat((byte)(0x11 * (tile + 1)), 32)).ToArray();
        var tileWords = Enumerable.Range(0, 64).Select(index => (ushort)((tileBytes[index * 2] << 8) | tileBytes[index * 2 + 1])).ToArray();
        var rom = new VideoPortProgram()
            .Register(0, 0x04).Register(1, 0x04).Register(2, 0x30).Register(4, 0x07).Register(5, 0x78)
            .Register(12, 0x81).Register(13, 0x2F).Register(15, 0x02).Register(16, 0x01)
            .CramWrite(0x20).Data(Colours())
            .VramWrite(0x20).Data(tileWords)
            .VramWrite(0xF000).Data(0x0090, 0x0500, 0x2001, 0x00A0)
            .Register(1, 0x44)
            .Build();
        VideoUploadRecorder? recorder = null;
        new ConsoleProgram().RunFrames(rom, 2, started => recorder = started.RecordUploads());

        // Act
        new ResourceExtractor().Write(recorder!, folder);

        // Assert
        var name = "ram-" + Convert.ToHexString(SHA1.HashData(tileBytes))[..8];
        var png = new IndexedPngReader().Read(Path.Combine(folder, "graphics", $"{name}.png"));
        (png.Width, png.Height).Should().Be((16, 16));
        new[] { png.Indices[0], png.Indices[8 * 16], png.Indices[8], png.Indices[8 * 16 + 8] }.Should().Equal(1, 2, 3, 4);
        File.ReadAllLines(Path.Combine(folder, "graphics", $"{name}.layout.txt")).Should().Equal(
            "tile 0 x 0 y 0", "tile 1 x 0 y 8", "tile 2 x 8 y 0", "tile 3 x 8 y 8");
    }

    [Test]
    public void resource_extraction_should_never_overwrite_an_existing_file()
    {
        // Arrange
        var (rom, _) = TwoTilesOnPlaneA();
        VideoUploadRecorder? recorder = null;
        new ConsoleProgram().RunFrames(rom, 2, started => recorder = started.RecordUploads());
        new ResourceExtractor().Write(recorder!, folder);
        var graphic = Directory.GetFiles(Path.Combine(folder, "graphics"), "*.png").Single();
        var palette = Directory.GetFiles(Path.Combine(folder, "palettes")).Single();
        File.WriteAllText(graphic, "edited picture");
        File.WriteAllText(palette, "#123456");

        // Act
        var extraction = new ResourceExtractor().Write(recorder!, folder);

        // Assert
        File.ReadAllText(graphic).Should().Be("edited picture");
        File.ReadAllText(palette).Should().Be("#123456");
        File.ReadAllLines(Path.Combine(folder, "resources.txt")).Should().ContainSingle();
        (extraction.GraphicsWritten, extraction.GraphicsPresent, extraction.PalettesWritten, extraction.PalettesPresent).Should().Be((0, 1, 0, 1));
    }

    private (byte[] Rom, byte[] TileBytes) TwoTilesOnPlaneA()
    {
        return TwoTilesOnPlaneA(program => program);
    }

    private (byte[] Rom, byte[] TileBytes) TwoTilesOnPlaneA(Func<VideoPortProgram, VideoPortProgram> afterTiles)
    {
        return TwoTilesOnPlaneA(afterTiles, program => program);
    }

    private (byte[] Rom, byte[] TileBytes) TwoTilesOnPlaneA(Func<VideoPortProgram, VideoPortProgram> afterTiles, Func<VideoPortProgram, VideoPortProgram> afterDisplay)
    {
        var tileBytes = new byte[64];
        for (var row = 0; row < 8; row++)
        {
            for (var column = 0; column < 8; column += 2)
            {
                var first = (column + row) & 15;
                var second = (column + 1 + row) & 15;
                tileBytes[row * 4 + column / 2] = (byte)((first << 4) | second);
                tileBytes[32 + row * 4 + column / 2] = (byte)(((15 - first) << 4) | (15 - second));
            }
        }

        var tileWords = Enumerable.Range(0, 32).Select(index => (ushort)((tileBytes[index * 2] << 8) | tileBytes[index * 2 + 1])).ToArray();
        var colours = Colours();
        var program = new VideoPortProgram()
            .Register(0, 0x04).Register(1, 0x04).Register(2, 0x30).Register(3, 0x2C).Register(4, 0x07)
            .Register(5, 0x78).Register(11, 0x00).Register(12, 0x81).Register(13, 0x2F).Register(15, 0x02)
            .Register(16, 0x01)
            .CramWrite(0x20).Data(colours)
            .VramWrite(0x20).Data(tileWords);
        var rom = afterDisplay(afterTiles(program)
            .VramWrite(0xC000).Data(0x2001, 0x2002)
            .Register(1, 0x44))
            .Build();
        return (rom, tileBytes);
    }

    private ushort[] Colours()
    {
        return Enumerable.Range(0, 16).Select(index => (ushort)(((index & 7) << 1) | (((index >> 1) & 7) << 5) | (((15 - index) & 7) << 9))).ToArray();
    }
}
