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
    public void first_user_interrupt_should_leave_user_memory_untouched_even_when_the_handler_traps()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x00, 0x00FFFE00)
            .Long(0x04, 0x200)
            .Long(0x78, 0x300)
            .Long(0x80, 0x320)
            .Words(0x200, 0x33FC, 0x8164, 0x00C0, 0x0004, 0x207C, 0x00FF, 0x1000, 0x4E60)
            .Words(0x210, 0x46FC, 0x0015, 0x60FE)
            .Words(0x300, 0x4E40, 0x220F, 0x4E73)
            .Words(0x320, 0x200F, 0x4E73);

        // Act
        var console = new ConsoleProgram().RunFrames(rom.Bytes, 2);

        // Assert
        console.Machine.DataRegisters[0].Should().Be(0xFFFDF4u);
        console.Machine.DataRegisters[1].Should().Be(0xFFFDFAu);
        console.Bus.Ram.Skip(0x0FF4).Take(12).Should().OnlyContain(value => value == 0);
        console.Machine.AddressRegisters[7].Should().Be(0xFF1000u);
        console.Machine.UserStackPointer.Should().Be(0xFFFE00u);
    }

    [Test]
    public void vertical_interrupt_should_stack_user_state_on_the_supervisor_stack_and_restore_both_pointers()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x00, 0x00FFFE00)
            .Long(0x04, 0x200)
            .Long(0x78, 0x300)
            .Words(0x200, 0x33FC, 0x8164, 0x00C0, 0x0004, 0x207C, 0x00FF, 0x1000, 0x4E60)
            .Words(0x210, 0x46FC, 0x0015, 0x60FE)
            .Words(0x300, 0x40C0, 0x220F, 0x3417, 0x262F, 0x0002, 0x5284, 0x4E73);

        // Act
        var console = new ConsoleProgram().RunFrames(rom.Bytes, 3);

        // Assert
        console.Machine.DataRegisters[0].Should().Be(0x2615u);
        console.Machine.DataRegisters[1].Should().Be(0xFFFDFAu);
        console.Machine.DataRegisters[2].Should().Be(0x0015u);
        console.Machine.DataRegisters[3].Should().Be(0x214u);
        console.Machine.DataRegisters[4].Should().Be(2u);
        console.Bus.Ram.Skip(0x0FFA).Take(6).Should().OnlyContain(value => value == 0);
        console.Machine.Status.Should().Be(0x0015);
        console.Machine.AddressRegisters[7].Should().Be(0xFF1000u);
        console.Machine.UserStackPointer.Should().Be(0xFFFE00u);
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

    [Test]
    public void genesis_console_should_count_sound_chip_writes_by_processor()
    {
        // Arrange
        var soundProgram = new byte[] { 0x3E, 0x2A, 0x32, 0x00, 0x40, 0x3E, 0x80, 0x32, 0x01, 0x40, 0x3E, 0x81, 0x32, 0x01, 0x40, 0x3E, 0x9F, 0x32, 0x11, 0x7F, 0x76 };
        var program = new VideoPortProgram()
            .Words(0x33FC, 0x0100, 0x00A1, 0x1100, 0x33FC, 0x0100, 0x00A1, 0x1200)
            .Words(0x13FC, 0x002B, 0x00A0, 0x4000, 0x13FC, 0x0080, 0x00A0, 0x4001)
            .Words(0x13FC, 0x002A, 0x00A0, 0x4000, 0x13FC, 0x0040, 0x00A0, 0x4001)
            .Words(0x13FC, 0x009F, 0x00C0, 0x0011);
        for (var index = 0; index < soundProgram.Length; index++)
        {
            program.Words(0x13FC, soundProgram[index], 0x00A0, (ushort)index);
        }

        var rom = program.Words(0x33FC, 0x0000, 0x00A1, 0x1200, 0x33FC, 0x0000, 0x00A1, 0x1100, 0x33FC, 0x0100, 0x00A1, 0x1200).Build();

        // Act
        var console = new ConsoleProgram().RunFrames(rom, 3);

        // Assert
        var counts = console.Bus.SoundWrites;
        (counts.MainFm, counts.MainDac, counts.MainPsg, counts.MainZ80Ram).Should().Be((4L, 1L, 1L, 21L));
        (counts.SoundFm, counts.SoundDac, counts.SoundPsg).Should().Be((3L, 2L, 1L));
        counts.Report().Should().Be("sound chips: FM 7 port writes (4 from the 68000, 3 from the Z80), DAC samples 1 from the 68000 and 2 from the Z80, "
            + "PSG 2 writes (1 from the 68000, 1 from the Z80), 21 bytes of Z80 RAM written by the 68000");
    }
}
