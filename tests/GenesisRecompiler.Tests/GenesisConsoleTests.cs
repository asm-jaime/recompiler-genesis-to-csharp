using FluentAssertions;
using GenesisRecompiler.Runtime.Hardware;
using GenesisRecompiler.Tests.Programs;

namespace GenesisRecompiler.Tests;

public sealed class GenesisConsoleTests
{
    [Test]
    public void genesis_console_should_draw_the_backdrop_colour_a_program_writes_to_cram()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x00, 0x00FFFE00)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x33FC, 0x8004, 0x00C0, 0x0004, 0x33FC, 0x8144, 0x00C0, 0x0004)
            .Words(0x210, 0x33FC, 0x8F02, 0x00C0, 0x0004, 0x33FC, 0x8700, 0x00C0, 0x0004)
            .Words(0x220, 0x23FC, 0xC000, 0x0000, 0x00C0, 0x0004, 0x33FC, 0x000E, 0x00C0, 0x0000, 0x60FE);

        // Act
        var console = new ConsoleProgram().RunFrames(rom.Bytes, 3);

        // Assert
        var middle = (112 * console.Renderer.Width + console.Renderer.Width / 2) * 3;
        console.Renderer.Rgb.AsSpan(middle, 3).ToArray().Should().Equal(238, 0, 0);
    }

    [Test]
    public void genesis_console_should_run_the_vertical_interrupt_routine_once_per_frame()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x00, 0x00FFFE00)
            .Long(0x04, 0x00000200)
            .Long(0x78, 0x00000300)
            .Words(0x200, 0x33FC, 0x8164, 0x00C0, 0x0004, 0x46FC, 0x2000, 0x60FE)
            .Words(0x300, 0x52B9, 0x00FF, 0x0000, 0x4E73);

        // Act
        var console = new ConsoleProgram().RunFrames(rom.Bytes, 10);

        // Assert
        var count = (console.Bus.Ram[0] << 24) | (console.Bus.Ram[1] << 16) | (console.Bus.Ram[2] << 8) | console.Bus.Ram[3];
        count.Should().Be(9);
    }

    [Test]
    public void genesis_console_should_read_pressed_buttons_through_the_controller_port()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x00, 0x00FFFE00)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x13FC, 0x0040, 0x00A1, 0x0009, 0x13FC, 0x0040, 0x00A1, 0x0003, 0x4E71)
            .Words(0x212, 0x13F9, 0x00A1, 0x0003, 0x00FF, 0x0000)
            .Words(0x21C, 0x13FC, 0x0000, 0x00A1, 0x0003, 0x4E71)
            .Words(0x226, 0x13F9, 0x00A1, 0x0003, 0x00FF, 0x0001, 0x60FE);

        // Act
        var console = new ConsoleProgram().RunFrames(rom.Bytes, 2, GenesisButtons.Start | GenesisButtons.B | GenesisButtons.Right);

        // Assert
        (console.Bus.Ram[0], console.Bus.Ram[1]).Should().Be(((byte)0x67, (byte)0x13));
    }

    [Test]
    public void genesis_console_should_raise_the_vertical_interrupt_and_status_from_the_frame_clock()
    {
        // Arrange
        var rom = new VideoPortProgram()
            .VerticalInterrupt(handler => handler.Words(0x33F9, 0x00C0, 0x0004, 0x00FF, 0x0004, 0x5279, 0x00FF, 0x0006))
            .Register(1, 0x64)
            .Words(0x3039, 0x00C0, 0x0004, 0x0800, 0x0007, 0x67F4, 0x33C0, 0x00FF, 0x0000)
            .Words(0x3239, 0x00C0, 0x0008, 0x33C1, 0x00FF, 0x0002)
            .EnableInterrupts()
            .Words(0x3039, 0x00C0, 0x0004, 0x0800, 0x0003, 0x66F4, 0x33C0, 0x00FF, 0x0008)
            .Build();

        // Act
        var recompiled = new ConsoleProgram().RunFrames(rom, 10);
        var interpreted = new ConsoleProgram().RunFrames(rom, 10, machine => new GenesisRecompiler.Comparator.InterpretedProgram(machine), _ => { }, _ => { });

        // Assert
        var words = Enumerable.Range(0, 5).Select(index => recompiled.Bus.Ram[index * 2] << 8 | recompiled.Bus.Ram[index * 2 + 1]).ToList();
        (words[0] & 0x88).Should().Be(0x88);
        (words[1] >> 8).Should().Be(recompiled.Clock.ActiveHeight);
        (words[2] & 0x88).Should().Be(0x08);
        words[3].Should().Be(9);
        (words[4] & 0x208).Should().Be(0x200);
        recompiled.Bus.Ram.Should().Equal(interpreted.Bus.Ram);
    }
}
