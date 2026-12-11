using FluentAssertions;
using GenesisRecompiler.Runtime.Hardware;
using GenesisRecompiler.Tests.Programs;

namespace GenesisRecompiler.Tests;

public sealed class SceneRendererTests
{
    [Test]
    public void scene_renderer_should_draw_the_same_lines_as_genesis_renderer_for_the_backdrop_only()
    {
        // Arrange
        var rom = new VideoPortProgram()
            .Register(0, 0x04).Register(1, 0x44).Register(12, 0x81).Register(15, 0x02).Register(7, 0x00)
            .CramWrite(0x00).Data(0x000E)
            .Build();

        // Act
        var console = RunComparing(rom, 3);

        // Assert
        (console.Renderer.Width, Pixel(console, 0, 0), Pixel(console, 319, 223)).Should().Be((320, 0xEE0000, 0xEE0000));
    }

    private GenesisConsole RunComparing(byte[] rom, int frames)
    {
        return new ConsoleProgram().RunFrames(rom, frames, console => console.CompareRenderers());
    }

    private int Pixel(GenesisConsole console, int column, int line)
    {
        var renderer = console.Renderer;
        var offset = (line * renderer.Width + column) * 3;
        return (renderer.Rgb[offset] << 16) | (renderer.Rgb[offset + 1] << 8) | renderer.Rgb[offset + 2];
    }
}
