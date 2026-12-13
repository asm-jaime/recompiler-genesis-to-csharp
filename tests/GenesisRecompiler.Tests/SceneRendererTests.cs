using System.Security.Cryptography;
using FluentAssertions;
using GenesisRecompiler.Runtime.Hardware;
using GenesisRecompiler.Runtime.Video;
using GenesisRecompiler.Tests.Programs;

namespace GenesisRecompiler.Tests;

public sealed class SceneRendererTests
{
    private const int Backdrop = 0x20;
    private const int TileCount = 48;
    private const int SolidColor14Tile = 44;
    private const int SolidColor15Tile = 45;
    private const int SolidColor5Tile = 46;
    private const int PlaneATable = 0xC000;
    private const int PlaneBTable = 0xE000;
    private const int WindowTable = 0xB000;
    private const int SpriteTable = 0xF000;
    private const int HorizontalScrollTable = 0xF800;
    private const int EmptyTableRegister2 = 0x08;
    private const int EmptyTableRegister4 = 0x01;

    [Test]
    public void scene_renderer_should_draw_the_same_lines_as_genesis_renderer_for_the_backdrop_only()
    {
        // Arrange
        var rom = new VideoPortProgram()
            .Register(0, 0x04).Register(1, 0x44).Register(12, 0x81).Register(15, 0x02).Register(7, 0x00)
            .CramWrite(0x00).Data(0x000E)
            .Build();

        // Act
        var (console, frames) = Draw(rom, 3);

        // Assert
        frames.Should().Be("6E49F6229E5F59DEFCCCBE2F962B138873689A01");
        (console.Renderer.Width, Pixel(console, 0, 0), Pixel(console, 319, 223)).Should().Be((320, 0xEE0000, 0xEE0000));
    }

    [Test]
    public void scene_renderer_should_draw_the_same_lines_as_genesis_renderer_for_the_display_switched_off()
    {
        // Arrange
        var rom = Scene().Register(1, 0x04).Build();

        // Act
        var (console, frames) = Draw(rom, 3);

        // Assert
        frames.Should().Be("4D4A932011D49138591AA38149A5DC52659D9288");
        (Pixel(console, 0, 0), Pixel(console, 8, 0), Pixel(console, 319, 223)).Should().Be((Rgb(Backdrop), Rgb(Backdrop), Rgb(Backdrop)));
    }

    [Test]
    public void scene_renderer_should_draw_the_same_lines_as_genesis_renderer_for_the_display_switched_off_and_on_mid_line()
    {
        // Arrange
        var rom = Sprites(Scene(), ManySprites())
            .Register(1, 0x44)
            .Repeat(program => program.Wait(1000).Register(1, 0x04).Wait(45).Register(1, 0x44))
            .Build();

        // Act
        var (console, frames) = Draw(rom, 4);

        // Assert
        frames.Should().Be("AC9176873DCD786C4E09BDC3EF7961E61B0CFA69");
        var lines = Enumerable.Range(0, 224).Select(line => Enumerable.Range(0, 320).Count(column => Pixel(console, column, line) == Rgb(Backdrop))).ToArray();
        lines.Should().Contain(320);
        lines.Should().Contain(count => count > 32 && count < 320);
    }

    [Test]
    public void scene_renderer_should_draw_the_same_lines_as_genesis_renderer_for_planes_with_priority_between_them()
    {
        // Arrange
        var rom = Scene().Register(1, 0x44).Build();

        // Act
        var (console, frames) = Draw(rom, 3);

        // Assert
        frames.Should().Be("8E4B7490034B210CDDCAF148FE9A4578EAA88206");
        (Pixel(console, 0, 0), Pixel(console, 8, 0)).Should().Be((Rgb(24), Rgb(40)));
    }

    [Test]
    public void scene_renderer_should_draw_the_same_lines_as_genesis_renderer_for_planes_with_full_scroll()
    {
        // Arrange
        var (still, _) = Draw(Scene().Register(1, 0x44).Build(), 3);
        var rom = Scene()
            .VramWrite(HorizontalScrollTable).Data(13, 13)
            .VsramWrite(0).Data(21, 21)
            .Register(1, 0x44)
            .Build();

        // Act
        var (console, frames) = Draw(rom, 3);

        // Assert
        frames.Should().Be("5B5A5FDE0264A7D39F554E14B5041F3635955D0D");
        var moved = Enumerable.Range(13, 307).SelectMany(column => Enumerable.Range(0, 203).Select(line => (column, line)))
            .Count(point => Pixel(console, point.column, point.line) != Pixel(still, point.column - 13, point.line + 21));
        moved.Should().Be(0);
    }

    [Test]
    public void scene_renderer_should_draw_the_same_lines_as_genesis_renderer_for_planes_with_line_and_cell_scroll()
    {
        // Arrange
        var (still, _) = Draw(Scene().Register(1, 0x44).Build(), 3);
        var lineScroll = Enumerable.Range(0, 224).SelectMany(line => new[] { (ushort)line, (ushort)line }).ToArray();
        VideoPortProgram Scrolled(int mode) => Scene().VramWrite(HorizontalScrollTable).DataFromRom(lineScroll).Register(11, mode).Register(1, 0x44);

        // Act
        var (byLine, lineFrames) = Draw(Scrolled(0x03).Build(), 3);
        var (byCell, cellFrames) = Draw(Scrolled(0x02).Build(), 3);

        // Assert
        (lineFrames, cellFrames).Should().Be(("58F0B2B82A9819F2D19F160A6773087BF00C51E7", "404B063064CBB18AB2E6C5CFCFCAB83F49FAB602"));
        var lineMoved = Enumerable.Range(0, 224).SelectMany(line => Enumerable.Range(line, 320 - line).Select(column => (column, line)))
            .Count(point => Pixel(byLine, point.column, point.line) != Pixel(still, point.column - point.line, point.line));
        var cellMoved = Enumerable.Range(0, 224).SelectMany(line => Enumerable.Range(line & 0xF8, 320 - (line & 0xF8)).Select(column => (column, line)))
            .Count(point => Pixel(byCell, point.column, point.line) != Pixel(still, point.column - (point.line & 0xF8), point.line));
        (lineMoved, cellMoved).Should().Be((0, 0));
    }

    [Test]
    public void scene_renderer_should_draw_the_same_lines_as_genesis_renderer_for_planes_with_two_cell_column_scroll()
    {
        // Arrange
        var (still, _) = Draw(Scene().Register(1, 0x44).Build(), 3);
        var columnScroll = Enumerable.Range(0, 20).SelectMany(column => new[] { (ushort)(column * 8), (ushort)(column * 8) }).ToArray();
        var rom = Scene().VsramWrite(0).DataFromRom(columnScroll).Register(11, 0x04).Register(1, 0x44).Build();

        // Act
        var (console, frames) = Draw(rom, 3);

        // Assert
        frames.Should().Be("D3FEABC201AB0446048A3405DAD201CA494E7C9C");
        var moved = Enumerable.Range(0, 320).SelectMany(column => Enumerable.Range(0, 224 - (column >> 4) * 8).Select(line => (column, line)))
            .Count(point => Pixel(console, point.column, point.line) != Pixel(still, point.column, point.line + (point.column >> 4) * 8));
        moved.Should().Be(0);
    }

    [Test]
    public void scene_renderer_should_draw_the_same_lines_as_genesis_renderer_for_every_scroll_mode_in_both_widths()
    {
        // Arrange
        var lineScroll = Enumerable.Range(0, 224).SelectMany(line => new[] { (ushort)((line * 3) & 0x3FF), (ushort)((0x200 - line * 5) & 0x3FF) }).ToArray();
        var columnScroll = Enumerable.Range(0, 20).SelectMany(column => new[] { (ushort)(column * 7), (ushort)((0x3F0 - column * 11) & 0x7FF) }).ToArray();
        var rom = Sprites(Scene(), ManySprites())
            .VramWrite(HorizontalScrollTable).DataFromRom(lineScroll)
            .VsramWrite(0).DataFromRom(columnScroll)
            .Register(1, 0x44)
            .Register(11, 0x00).WaitFrames(1).Register(11, 0x01).WaitFrames(1).Register(11, 0x02).WaitFrames(1)
            .Register(11, 0x03).WaitFrames(1).Register(11, 0x07).WaitFrames(1).Register(11, 0x04).WaitFrames(1)
            .Register(12, 0x00).Register(11, 0x07).WaitFrames(1).Register(11, 0x06).WaitFrames(1)
            .Register(16, 0x10).WaitFrames(1).Register(12, 0x81).WaitFrames(1).Register(11, 0x05).WaitFrames(1)
            .Build();

        // Act
        var (console, frames) = Draw(rom, 14);

        // Assert
        frames.Should().Be("0FB143BBC2AE83B6D533D9450A7018E62B990A1F");
        console.Renderer.Width.Should().Be(320);
    }

    [Test]
    public void scene_renderer_should_draw_the_same_lines_as_genesis_renderer_for_a_32_by_64_cell_plane()
    {
        // Arrange
        var rom = Scene(32, 64).Register(16, 0x10).VsramWrite(0).Data(256, 256).Register(1, 0x44).Build();

        // Act
        var (console, frames) = Draw(rom, 3);

        // Assert
        frames.Should().Be("32CA80175184629E5C5DBCD0288141398031AE2E");
        Pixel(console, 8, 0).Should().Be(Rgb(44));
    }

    [Test]
    public void scene_renderer_should_draw_the_same_lines_as_genesis_renderer_for_the_window_on_each_side_beside_a_scrolled_plane()
    {
        // Arrange
        var rom = Scene()
            .VramWrite(HorizontalScrollTable).Data(3, 0)
            .Register(1, 0x44)
            .Register(17, 0x05).WaitFrames(1).Register(17, 0x85).WaitFrames(1)
            .Register(17, 0x00).Register(18, 0x85).WaitFrames(1).Register(18, 0x05).WaitFrames(1)
            .Build();

        // Act
        var (console, frames) = Draw(rom, 7);

        // Assert
        frames.Should().Be("ABC97E6863ED3DFD2B6509F1008156B0A7C8C029");
        (Pixel(console, 0, 0), Pixel(console, 0, 40)).Should().Be((Rgb(63), Rgb(24)));
    }

    [Test]
    public void scene_renderer_should_draw_the_same_lines_as_genesis_renderer_for_sprites_of_every_size_flip_and_priority()
    {
        // Arrange
        var rom = Sprites(Scene(), ManySprites()).Register(1, 0x44).Build();

        // Act
        var (console, frames) = Draw(rom, 3);

        // Assert
        frames.Should().Be("398C1F5F6FBFA5BB60100C8A0EB013FAA74163F3");
        (Pixel(console, 16, 8), Pixel(console, 34, 20)).Should().Be((Rgb(1), Rgb(27)));
    }

    [Test]
    public void scene_renderer_should_draw_the_same_lines_as_genesis_renderer_for_the_sprite_limits_and_the_mask_at_x_zero()
    {
        // Arrange
        var wide = Enumerable.Range(0, 12).Select(index => new SpriteSpec(index * 24, 0, 4, 1, 40, index % 4, false, false, false));
        var narrow = Enumerable.Range(0, 22).Select(index => new SpriteSpec(index * 10, 100, 1, 1, SolidColor5Tile, 1, false, false, false));
        var masking = new[]
        {
            new SpriteSpec(40, 160, 1, 1, SolidColor5Tile, 2, false, false, false),
            new SpriteSpec(-128, 160, 1, 1, SolidColor5Tile, 2, false, false, false),
            new SpriteSpec(80, 160, 1, 1, SolidColor5Tile, 3, false, false, false),
            new SpriteSpec(-128, 8, 1, 2, SolidColor5Tile, 2, false, false, false),
            new SpriteSpec(60, 8, 1, 2, SolidColor5Tile, 3, false, false, false)
        };
        var rom = Sprites(Scene(), [.. wide, .. narrow, .. masking])
            .Register(2, EmptyTableRegister2).Register(4, EmptyTableRegister4).Register(1, 0x44)
            .Build();

        // Act
        var (console, frames) = Draw(rom, 3);

        // Assert
        frames.Should().Be("22ECF55CC061F379DB327EFF92E5022557E7489C");
        (Pixel(console, 230, 0), Pixel(console, 260, 0)).Should().Be((Rgb(31), Rgb(Backdrop)));
        (Pixel(console, 190, 100), Pixel(console, 200, 100)).Should().Be((Rgb(21), Rgb(Backdrop)));
        (Pixel(console, 40, 160), Pixel(console, 80, 160)).Should().Be((Rgb(37), Rgb(Backdrop)));
        (Pixel(console, 60, 8), Pixel(console, 60, 9)).Should().Be((Rgb(Backdrop), Rgb(53)));
    }

    [Test]
    public void scene_renderer_should_draw_the_same_lines_as_genesis_renderer_for_sprites_on_a_line_whose_display_is_switched_on_in_blanking()
    {
        // Arrange
        var bands = Enumerable.Range(0, 7).SelectMany(band => Enumerable.Range(0, 7).Select(index =>
            new SpriteSpec(index * 40, band * 32, 4, 4, 1 + index, index % 4, false, false, false)));
        var rom = Sprites(Scene(), [.. bands])
            .Register(2, EmptyTableRegister2).Register(4, EmptyTableRegister4).Register(1, 0x44)
            .Repeat(program => program.Wait(1000).Register(1, 0x04).Wait(45).Register(1, 0x44))
            .Build();

        // Act
        var (console, frames) = Draw(rom, 4);

        // Assert
        frames.Should().Be("4879A06722B065781D4441093971B501D645844A");
        var rightmost = Enumerable.Range(0, 224)
            .Select(line => Enumerable.Range(0, 320).LastOrDefault(column => Pixel(console, column, line) != Rgb(Backdrop), -1))
            .ToArray();
        rightmost.Should().Contain(column => column > 240);
        rightmost.Should().Contain(column => column >= 0 && column < 160);
    }

    [Test]
    public void scene_renderer_should_draw_the_same_lines_as_genesis_renderer_for_shadow_and_highlight_with_operator_sprites()
    {
        // Arrange
        var operators = new[]
        {
            new SpriteSpec(16, 8, 1, 1, SolidColor14Tile, 3, false, false, false),
            new SpriteSpec(8, 0, 1, 1, SolidColor15Tile, 3, true, false, false),
            new SpriteSpec(48, 48, 4, 4, SolidColor14Tile, 2, false, false, false),
            new SpriteSpec(96, 48, 2, 2, SolidColor5Tile, 1, true, false, false),
            new SpriteSpec(130, 60, 4, 4, SolidColor15Tile, 3, false, false, false),
            new SpriteSpec(170, 60, 4, 4, SolidColor14Tile, 3, true, false, false)
        };
        var rom = Sprites(Scene(), [.. operators, .. ManySprites()])
            .Register(12, 0x89).Register(1, 0x44)
            .Build();

        // Act
        var (console, frames) = Draw(rom, 3);

        // Assert
        frames.Should().Be("C0B9DD71F929B8DC8FC0EDA0B14E9C98489A93A4");
        (Pixel(console, 16, 8), Pixel(console, 8, 0), Pixel(console, 0, 0)).Should().Be((Rgb(20), Rgb(40, ColorIntensity.Shadow), Rgb(24)));
    }

    [Test]
    public void scene_renderer_should_draw_the_same_lines_as_genesis_renderer_for_a_horizontal_interrupt_that_changes_scroll_and_colour()
    {
        // Arrange
        var (still, _) = Draw(Scene().Register(1, 0x44).Build(), 3);
        var rom = Scene()
            .HorizontalInterrupt(handler => handler.VramWrite(HorizontalScrollTable).Data(16, 16).CramWrite(48).Data(PackedColor(7)))
            .VerticalInterrupt(handler => handler.VramWrite(HorizontalScrollTable).Data(0, 0).CramWrite(48).Data(PackedColor(24)))
            .Register(0, 0x14).Register(10, 63).Register(1, 0x64)
            .EnableInterrupts()
            .Build();

        // Act
        var (console, frames) = Draw(rom, 4);

        // Assert
        frames.Should().Be("B2C73588BB2D2D73060E7496D22F7C3F24CD26BC");
        var top = Enumerable.Range(0, 60).SelectMany(line => Enumerable.Range(0, 320).Select(column => Pixel(console, column, line))).ToHashSet();
        var bottom = Enumerable.Range(70, 154).SelectMany(line => Enumerable.Range(0, 320).Select(column => Pixel(console, column, line))).ToHashSet();
        (top.Contains(Rgb(24)), top.Contains(Rgb(7)), bottom.Contains(Rgb(24)), bottom.Contains(Rgb(7))).Should().Be((true, false, false, true));
        var moved = Enumerable.Range(70, 154).SelectMany(line => Enumerable.Range(16, 304).Select(column => (column, line)))
            .Count(point => Pixel(console, point.column, point.line) != Recoloured(Pixel(still, point.column - 16, point.line)));
        moved.Should().Be(0);
    }

    [Test]
    public void scene_renderer_should_draw_the_same_lines_as_genesis_renderer_for_the_width_change_between_frames()
    {
        // Arrange
        var rom = Sprites(Scene(), ManySprites()).Register(1, 0x44).WaitFrames(2).Register(12, 0x00).Build();

        // Act
        var (console, frames) = Draw(rom, 5);

        // Assert
        frames.Should().Be("1B6751FB21592C3130470035285AD56C949C7D78");
        (console.Renderer.Width, Pixel(console, 0, 0), Pixel(console, 8, 0)).Should().Be((256, Rgb(24), Rgb(40)));
    }

    [Test]
    public void sprite_color_should_change_only_visible_sprite_pixels_and_preserve_palette_memory()
    {
        // Arrange
        var sprite = new SpriteSpec(16, 8, 1, 1, SolidColor5Tile, 2, true, false, false);
        var rom = Sprites(Scene(), [sprite]).Register(1, 0x44).Build();
        var observed = new HashSet<(int Tile, int Index, int Color)>();

        // Act
        var console = new ConsoleProgram().RunFrames(rom, 3, target =>
        {
            target.Renderer.SpriteColor = (tile, index, color) =>
            {
                observed.Add((tile, index, color));
                return 0xFEDCBA;
            };
        });

        // Assert
        observed.Should().Equal((SolidColor5Tile, 37, Rgb(37)));
        Pixel(console, 16, 8).Should().Be(0xFEDCBA);
        Pixel(console, 0, 0).Should().Be(Rgb(24));
        console.Video.Palettes.Rgb(2, 5, ColorIntensity.Normal).Should().Be(Rgb(37));
    }

    private VideoPortProgram Scene(int planeColumns = 64, int planeRows = 32)
    {
        return new VideoPortProgram()
            .Register(0, 0x04).Register(1, 0x04).Register(2, PlaneATable >> 10).Register(3, WindowTable >> 10)
            .Register(4, PlaneBTable >> 13).Register(5, SpriteTable >> 9).Register(7, Backdrop).Register(11, 0x00)
            .Register(12, 0x81).Register(13, HorizontalScrollTable >> 10).Register(15, 0x02).Register(16, 0x01)
            .CramWrite(0).DataFromRom([.. Enumerable.Range(0, 64).Select(PackedColor)])
            .VramWrite(0x20).DataFromRom(Tiles())
            .VramWrite(PlaneATable).DataFromRom(PlaneCells(planeColumns, planeRows, PlaneACell))
            .VramWrite(PlaneBTable).DataFromRom(PlaneCells(planeColumns, planeRows, PlaneBCell))
            .VramWrite(WindowTable).DataFromRom(PlaneCells(64, 28, WindowCell));
    }

    private VideoPortProgram Sprites(VideoPortProgram program, SpriteSpec[] sprites)
    {
        var words = new List<ushort>();
        for (var index = 0; index < sprites.Length; index++)
        {
            var sprite = sprites[index];
            var link = index + 1;
            if (index == sprites.Length - 1)
            {
                link = 0;
            }
            var attribute = sprite.Tile | (sprite.Palette << 13);
            if (sprite.Priority)
            {
                attribute |= 0x8000;
            }
            if (sprite.HorizontalFlip)
            {
                attribute |= 0x800;
            }
            if (sprite.VerticalFlip)
            {
                attribute |= 0x1000;
            }
            var size = ((sprite.WidthCells - 1) << 10) | ((sprite.HeightCells - 1) << 8);
            words.AddRange([(ushort)(sprite.Y + 128), (ushort)(size | link), (ushort)attribute, (ushort)(sprite.X + 128)]);
        }
        return program.VramWrite(SpriteTable).DataFromRom([.. words]);
    }

    private SpriteSpec[] ManySprites()
    {
        return [.. Enumerable.Range(0, 16).Select(index => new SpriteSpec(
            16 + index * 18, 8 + index * 12, index % 4 + 1, index / 4 + 1, 1 + index * 2, index % 4,
            index % 2 == 1, index % 3 == 1, index % 5 == 2))];
    }

    private ushort[] Tiles()
    {
        var words = new List<ushort>();
        for (var tile = 1; tile < TileCount; tile++)
        {
            for (var row = 0; row < 8; row++)
            {
                var pixels = Enumerable.Range(0, 8).Select(column => TileColor(tile, column, row)).ToArray();
                words.Add((ushort)((pixels[0] << 12) | (pixels[1] << 8) | (pixels[2] << 4) | pixels[3]));
                words.Add((ushort)((pixels[4] << 12) | (pixels[5] << 8) | (pixels[6] << 4) | pixels[7]));
            }
        }
        return [.. words];
    }

    private int TileColor(int tile, int column, int row)
    {
        return tile switch
        {
            SolidColor14Tile => 14,
            SolidColor15Tile => 15,
            SolidColor5Tile => 5,
            _ => (column + row * 2 + tile) & 15
        };
    }

    private ushort[] PlaneCells(int columns, int rows, Func<int, int, int> cell)
    {
        return [.. Enumerable.Range(0, rows).SelectMany(row => Enumerable.Range(0, columns).Select(column => (ushort)cell(column, row)))];
    }

    private int PlaneACell(int column, int row)
    {
        return Cell(1 + (column + row) % 7, 1, row % 4 == 0 && column % 2 == 0, column % 3 == 0, row % 5 == 2);
    }

    private int PlaneBCell(int column, int row)
    {
        return Cell(8 + (column * 2 + row) % 7, 2, column % 4 == 1, row % 2 == 1, column % 3 == 1);
    }

    private int WindowCell(int column, int row)
    {
        return Cell(15 + (column + row * 2) % 5, 3, row % 3 == 1, false, false);
    }

    private int Cell(int tile, int palette, bool priority, bool horizontalFlip, bool verticalFlip)
    {
        var cell = tile | (palette << 13);
        if (priority)
        {
            cell |= 0x8000;
        }
        if (horizontalFlip)
        {
            cell |= 0x800;
        }
        if (verticalFlip)
        {
            cell |= 0x1000;
        }
        return cell;
    }

    private ushort PackedColor(int index)
    {
        return (ushort)((((index >> 3) & 7) << 5) | ((index & 7) << 1));
    }

    private int Rgb(int index, ColorIntensity intensity = ColorIntensity.Normal)
    {
        return (Level(index & 7, intensity) << 16) | (Level((index >> 3) & 7, intensity) << 8);
    }

    private int Level(int component, ColorIntensity intensity)
    {
        return intensity switch
        {
            ColorIntensity.Shadow => component * 17,
            ColorIntensity.Highlight => (component + 7) * 17,
            _ => component * 34
        };
    }

    private int Recoloured(int colour)
    {
        if (colour == Rgb(24))
        {
            return Rgb(7);
        }
        return colour;
    }

    private (GenesisConsole Console, string FramesSha1) Draw(byte[] rom, int frames)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        var console = new ConsoleProgram().RunFrames(rom, frames, _ => { }, completed =>
        {
            hash.AppendData([(byte)(completed.Renderer.Width >> 8), (byte)completed.Renderer.Width]);
            hash.AppendData(completed.Renderer.Rgb);
        });
        return (console, Convert.ToHexString(hash.GetHashAndReset()));
    }

    private int Pixel(GenesisConsole console, int column, int line)
    {
        var renderer = console.Renderer;
        var offset = (line * renderer.Width + column) * 3;
        return (renderer.Rgb[offset] << 16) | (renderer.Rgb[offset + 1] << 8) | renderer.Rgb[offset + 2];
    }

    private readonly record struct SpriteSpec(int X, int Y, int WidthCells, int HeightCells, int Tile, int Palette, bool Priority, bool HorizontalFlip, bool VerticalFlip);
}
