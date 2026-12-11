using FluentAssertions;
using GenesisRecompiler.Runtime.Video;
using GenesisRecompiler.Tests.Programs;

namespace GenesisRecompiler.Tests;

public sealed class VideoSceneTests
{
    [Test]
    public void video_scene_should_hold_the_tiles_planes_sprites_and_palettes_a_program_writes()
    {
        // Arrange
        var rom = new VideoPortProgram()
            .Register(0, 0x04).Register(1, 0x44).Register(2, 0x30).Register(3, 0x2C).Register(4, 0x07)
            .Register(5, 0x78).Register(11, 0x00).Register(12, 0x81).Register(13, 0x2F).Register(15, 0x02)
            .Register(16, 0x01)
            .CramWrite(0x24).Data(0x00EE)
            .VramWrite(0x20).Data(0x1234, 0x5678)
            .VramWrite(0x40).Data(0x9ABC, 0xDEF0)
            .VramWrite(0xC106).Data(0xA801)
            .VramWrite(0xE080).Data(0x5002)
            .VramWrite(0xB002).Data(0x6001)
            .VramWrite(0xF000).Data(0x0090, 0x0400, 0x2002, 0x00A0)
            .VramWrite(0xBC00).Data(0x0010, 0x0020)
            .VsramWrite(0x00).Data(0x0030, 0x0040)
            .Register(2, 0x28)
            .VramWrite(0xA106).Data(0x0002)
            .Build();

        // Act
        var video = new ConsoleProgram().RunFrames(rom, 2).Video;

        // Assert
        video.Palettes.Packed(1, 2).Should().Be(0x3F);
        video.Palettes.Rgb(1, 2, ColorIntensity.Normal).Should().Be(0xEEEE00);
        Enumerable.Range(0, 8).Select(column => video.Patterns.Pixel(1, column, 0)).Should().Equal(1, 2, 3, 4, 5, 6, 7, 8);
        Enumerable.Range(0, 8).Select(column => video.Patterns.Pixel(2, column, 0)).Should().Equal(9, 10, 11, 12, 13, 14, 15, 0);
        video.PlaneA.Cell(3, 2).Should().Be(new CellAttribute(0x0002));
        video.PlaneB.Cell(0, 1).Should().BeEquivalentTo(new { Tile = 2, PaletteLine = 2, Priority = false, HorizontalFlip = false, VerticalFlip = true });
        video.Window.Cell(1, 0).Should().BeEquivalentTo(new { Tile = 1, PaletteLine = 3, Priority = false });
        video.Sprites.Entry(0).Should().BeEquivalentTo(new
        {
            Vertical = 0x90, Horizontal = 0xA0, WidthCells = 2, HeightCells = 1, Link = 0,
            Attribute = new { Tile = 2, PaletteLine = 1 }
        });
        video.HorizontalScroll.Line(0).Should().Be(new PlaneScroll(0x10, 0x20));
        video.VerticalScroll.Column(0).Should().Be(new PlaneScroll(0x30, 0x40));
    }

    [Test]
    public void vertical_scroll_table_should_give_the_wide_mode_left_column_as_both_last_column_values_combined()
    {
        // Arrange
        var rom = new VideoPortProgram()
            .Register(1, 0x04).Register(15, 0x02)
            .VsramWrite(0x4C).Data(0x0123, 0x0731)
            .Build();

        // Act
        var video = new ConsoleProgram().RunFrames(rom, 1).Video;

        // Assert
        (video.VerticalScroll.Column(19), video.VerticalScroll.WideModeLeftColumn).Should().Be((new PlaneScroll(0x123, 0x731), 0x121));
    }
}
