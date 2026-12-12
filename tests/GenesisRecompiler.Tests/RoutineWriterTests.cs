using System.Text.RegularExpressions;
using FluentAssertions;
using GenesisRecompiler.Discovery;
using GenesisRecompiler.Runtime;
using GenesisRecompiler.Tests.Programs;
using GenesisRecompiler.Writing;

namespace GenesisRecompiler.Tests;

public sealed class RoutineWriterTests
{
    [Test]
    public void movep_should_transfer_alternate_bytes_without_changing_flags()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x207C, 0x00FF, 0x0008, 0x203C, 0x1234, 0x5678, 0x72FF, 0x44FC, 0x001F)
            .Words(0x212, 0x0188, 0xFFF8, 0x01C8, 0xFFF9, 0x0308, 0xFFF9, 0x0548, 0xFFF9)
            .Words(0x222, 0x40C3, 0x2828, 0xFFF8, 0x4E75);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        outcome.Registers[1].Should().Be(0xFFFF1234u);
        outcome.Registers[2].Should().Be(0x12345678u);
        outcome.Registers[3].Should().Be(0x271Fu);
        outcome.Registers[4].Should().Be(0x56127834u);
    }

    [Test]
    public void decimal_arithmetic_should_preserve_extend_and_cumulative_zero_across_bytes()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x7001, 0x7299, 0x7499, 0x7600, 0x7800, 0x7A01, 0x44FC, 0x0004)
            .Words(0x210, 0xC300, 0xC503, 0x40C6, 0x8903, 0x8B03, 0x4E75);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        outcome.Registers[1].Should().Be(0xFFFFFF00u);
        outcome.Registers[2].Should().Be(0xFFFFFF00u);
        outcome.Registers[6].Should().Be(0x2715u);
        outcome.Registers[4].Should().Be(0x99u);
        outcome.Registers[5].Should().Be(0u);
        outcome.Registers[17].Should().Be(0x2700u);
    }

    [Test]
    public void sbcd_should_predecrement_a_shared_stack_pointer_twice_in_source_order()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x2F3C, 0x12AA, 0x03BB, 0x588F, 0x8F0F, 0x301F, 0x321F, 0x4E75);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        outcome.Registers[0].Should().Be(0x09AAu);
        outcome.Registers[1].Should().Be(0x03BBu);
    }

    [Test]
    public void nbcd_should_increment_the_destination_once_and_pass_the_borrow_to_a_register()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x207C, 0x00FF, 0x0000, 0x30BC, 0x21AA, 0x44FC, 0x0014)
            .Words(0x20E, 0x4818, 0x40C1, 0x4800, 0x40C2, 0x3628, 0xFFFF, 0x4E75);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        outcome.Registers[8].Should().Be(0x00FF0001u);
        outcome.Registers[3].Should().Be(0x78AAu);
        outcome.Registers[1].Should().Be(0x2713u);
        outcome.Registers[0].Should().Be(0x99u);
        outcome.Registers[2].Should().Be(0x2719u);
    }

    [Test]
    public void routine_writer_should_write_one_method_per_routine_with_labels_only_where_jumped()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x7003, 0x5381, 0x51C8, 0xFFFC, 0x6100, 0x0006, 0x4E75)
            .Words(0x210, 0x5282, 0x4E75);
        var map = new RoutineDiscovery().Discover(rom.Bytes);

        // Act
        var source = new RoutineWriter().Write(map, "RecompiledProgram");

        // Assert
        source.Should().Contain("public void Routine000200()").And.Contain("public void Routine000210()");
        Regex.Matches(source, @"^\s*(Address[0-9A-F]{6}):", RegexOptions.Multiline).Select(match => match.Groups[1].Value)
            .Should().Equal("Address000202");
    }

    [Test]
    public void recompiled_routines_should_equal_the_reference_for_a_loop_a_condition_and_a_call()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x7003, 0x7200, 0x5281, 0x0C81, 0x0000, 0x0002, 0x6602, 0x5282, 0x6100, 0x001E, 0x51C8, 0xFFEE)
            .Words(0x218, 0x33C1, 0x00FF, 0x0000, 0x4E75)
            .Words(0x230, 0x5283, 0x23C3, 0x00FF, 0x0004, 0x4E75);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        (outcome.Registers[1], outcome.Registers[2], outcome.Registers[3]).Should().Be((4u, 1u, 4u));
    }

    [Test]
    public void recompiled_routines_should_equal_the_reference_for_a_pc_relative_jump_table()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x7001, 0x6100, 0x001C, 0x2602, 0x7002, 0x6100, 0x0014, 0x4E75)
            .Words(0x220, 0xD040, 0x303B, 0x0006, 0x4EFB, 0x0002, 0x0006, 0x000A, 0x000E)
            .Words(0x230, 0x7405, 0x4E75, 0x7406, 0x4E75, 0x7407, 0x4E75);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        (outcome.Registers[2], outcome.Registers[3]).Should().Be((7u, 6u));
    }

    [Test]
    public void recompiled_routines_should_equal_the_reference_for_a_call_through_a_register()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x41F9, 0x0000, 0x0220, 0x4E90, 0x43FA, 0x0026, 0x4E91, 0x4E75)
            .Words(0x220, 0x7201, 0x4E75)
            .Words(0x230, 0x7402, 0x4E75);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        (outcome.Registers[1], outcome.Registers[2]).Should().Be((1u, 2u));
    }

    [Test]
    public void recompiled_routines_should_equal_the_reference_for_a_jump_into_another_routine()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x6100, 0x000E, 0x6100, 0x001A, 0x4E75)
            .Words(0x210, 0x7001, 0x4EF9, 0x0000, 0x0220)
            .Words(0x220, 0x5280, 0x4E75);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        outcome.Registers[0].Should().Be(3u);
    }

    [Test]
    public void recompiled_routines_should_equal_the_reference_for_a_routine_that_jumps_below_its_entry()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x6100, 0x0012, 0x4E75)
            .Words(0x210, 0x7203, 0x4E75, 0x7001, 0x60F8);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        (outcome.Registers[0], outcome.Registers[1]).Should().Be((1u, 3u));
    }

    [Test]
    public void recompiled_routines_should_equal_the_reference_when_a_callee_returns_to_its_callers_caller()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x6100, 0x000E, 0x7405, 0x4E75)
            .Words(0x210, 0x7001, 0x6100, 0x000C, 0x7202, 0x4E75)
            .Words(0x220, 0x588F, 0x4E75);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        (outcome.Registers[0], outcome.Registers[1], outcome.Registers[2]).Should().Be((1u, 0u, 5u));
    }

    [Test]
    public void recompiled_routines_should_equal_the_reference_when_a_callee_returns_past_the_instruction_after_its_call()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x6706, 0x6100, 0x000C, 0x6002, 0x7C01, 0x7E09, 0x4E75)
            .Words(0x210, 0x5497, 0x4E75);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        (outcome.Registers[6], outcome.Registers[7]).Should().Be((1u, 9u));
    }

    [Test]
    public void recompiled_routines_should_equal_the_reference_when_an_address_is_pushed_and_returned_to()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x6100, 0x000E, 0x7804, 0x4E75)
            .Words(0x210, 0x487A, 0x0006, 0x4E75, 0x4AFC, 0x7603, 0x4E75);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        (outcome.Registers[3], outcome.Registers[4]).Should().Be((3u, 4u));
    }

    [Test]
    public void recompiled_routines_should_equal_the_reference_when_a_routine_copied_into_ram_is_called()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x207C, 0x00FF, 0xF000, 0x227C, 0x0000, 0x0300, 0x20D9, 0x3091, 0x4EB9, 0x00FF, 0xF000, 0x7204, 0x4E75)
            .Words(0x300, 0x7005, 0x4E75);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        (outcome.Registers[0], outcome.Registers[1]).Should().Be((5u, 4u));
    }

    [Test]
    public void recompiled_routines_should_equal_the_reference_when_routines_switch_stacks()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x6100, 0x000E, 0x7A07, 0x4E75)
            .Words(0x210, 0x23CF, 0x00FF, 0x0000, 0x2E7C, 0x00FF, 0x8000, 0x2F3C, 0x0000, 0x0230, 0x4E75)
            .Words(0x230, 0x7C06, 0x2E79, 0x00FF, 0x0000, 0x4E75);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        (outcome.Registers[5], outcome.Registers[6]).Should().Be((7u, 6u));
    }

    [Test]
    public void recompiled_routines_should_refuse_by_name_a_return_to_an_address_without_code()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x2F3C, 0x00FF, 0x0100, 0x4E75);

        // Act
        var run = () => new ProgramComparison().Recompiled(rom.Bytes);

        // Assert
        run.Should().Throw<NotSupportedException>().WithMessage("*FF0100*");
    }

    [Test]
    public void routine_writer_should_write_a_refused_instruction_as_a_named_throw()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x7001, 0x4AFC);
        var map = new RoutineDiscovery().Discover(rom.Bytes);

        // Act
        var source = new RoutineWriter().Write(map, "RecompiledProgram");

        // Assert
        source.Should().Contain("throw new NotSupportedException(\"000202 Illegal is not recompiled: the runtime has no operation for it\");");
        new InMemoryCompiler().Compile(source).GetType("RecompiledProgram").Should().NotBeNull();
    }

    [Test]
    public void routine_writer_should_name_video_commands_through_an_address_register_only_while_it_holds_the_control_port()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x4DF9, 0x00C0, 0x0004, 0x3CBC, 0x8164, 0x6100, 0x0014, 0x3CBC, 0x8174, 0x4E75)
            .Words(0x220, 0x4E75);
        var map = new RoutineDiscovery().Discover(rom.Bytes);

        // Act
        var source = new RoutineWriter().Write(map, "RecompiledProgram");

        // Assert
        source.Should().Contain("machine.SetVideoRegister(VideoRegister.ModeSet2, 0x64, machine.Indirect(6));")
            .And.Contain("machine.Move(RecompiledSize.Word, machine.Immediate(0x8174), machine.Indirect(6));");
    }

    [Test]
    public void recompiled_routines_should_equal_the_reference_when_named_video_commands_set_registers_and_addresses()
    {
        // Arrange
        var rom = new VideoPortProgram()
            .Register(0, 0x04).Register(1, 0x14).Words(0x40F9, 0x00FF, 0x0000)
            .Register(15, 0x02).Register(12, 0x81).Register(7, 0x21)
            .VramWrite(0x20).Words(0x40F9, 0x00FF, 0x0002).Data(0x1234, 0x5678, 0x9ABC)
            .Words(0x4DF9, 0x00C0, 0x0004)
            .Words(0x2CBC, 0xC000, 0x0000, 0x40F9, 0x00FF, 0x0004).Data(0x0EEE, 0x00E0, 0x0E00)
            .Words(0x3CBC, 0x8F01, 0x3CBC, 0x9310, 0x3CBC, 0x9400, 0x3CBC, 0x9780)
            .Words(0x2CBC, 0x4100, 0x0080, 0x40F9, 0x00FF, 0x0006).Data(0xAB00)
            .WaitFrames(1)
            .Words(0x3CBC, 0x8F02)
            .VsramWrite(0x02).Data(0x0010, 0x0020)
            .Words(0x7000, 0x44FC, 0x0000)
            .Register(1, 0x54).Words(0x40F9, 0x00FF, 0x0008)
            .Build();
        var source = new RoutineWriter().Write(new RoutineDiscovery().Discover(rom), "RecompiledProgram");

        // Act
        var recompiled = new ConsoleProgram().RunFrames(rom, 3);
        var interpreted = new ConsoleProgram().RunFrames(rom, 3, machine => new GenesisRecompiler.Comparator.InterpretedProgram(machine), _ => { }, _ => { });

        // Assert
        source.Should().Contain("machine.SetVideoRegister(VideoRegister.ModeSet2, 0x14);")
            .And.Contain("machine.SetVideoAddress(VideoAccess.VramWrite, 0x0020);")
            .And.Contain("machine.SetVideoAddress(VideoAccess.CramWrite, 0x0000, machine.Indirect(6));")
            .And.Contain("machine.SetVideoRegister(VideoRegister.DmaSourceHigh, 0x80, machine.Indirect(6));")
            .And.Contain("machine.SetVideoAddress(VideoAccess.VramDma, 0x0100, machine.Indirect(6));")
            .And.Contain("machine.SetVideoAddress(VideoAccess.VsramWrite, 0x0002);");
        var video = recompiled.VideoMemory;
        var reference = interpreted.VideoMemory;
        Enumerable.Range(0, 0x10000).Select(video.ReadVram).Should().Equal(Enumerable.Range(0, 0x10000).Select(reference.ReadVram));
        Enumerable.Range(0, 64).Select(index => video.ReadCram(index * 2)).Should().Equal(Enumerable.Range(0, 64).Select(index => reference.ReadCram(index * 2)));
        Enumerable.Range(0, 40).Select(index => video.ReadVsram(index * 2)).Should().Equal(Enumerable.Range(0, 40).Select(index => reference.ReadVsram(index * 2)));
        Enumerable.Range(0, 24).Select(register => video.ReadRegister(register)).Should().Equal(Enumerable.Range(0, 24).Select(register => reference.ReadRegister(register)));
        recompiled.Bus.Ram.Should().Equal(interpreted.Bus.Ram);
        recompiled.Machine.DataRegisters.Should().Equal(interpreted.Machine.DataRegisters);
        recompiled.Machine.AddressRegisters.Should().Equal(interpreted.Machine.AddressRegisters);
        recompiled.Machine.Status.Should().Be(interpreted.Machine.Status);
        (video.ReadVram(0x21), video.ReadVram(0x108), video.ReadVsram(4)).Should().Be(((byte)0x34, (byte)0xAB, (ushort)0x0020));
        new[] { 0, 2, 4, 8 }.Select(offset => recompiled.Bus.Ram[offset] << 8 | recompiled.Bus.Ram[offset + 1]).Should().Equal(0x2708, 0x2700, 0x2708, 0x2708);
    }

    [Test]
    public void recompiled_routines_should_equal_the_reference_when_video_writes_are_lowered()
    {
        // Arrange
        var rom = new VideoPortProgram()
            .Register(1, 0x14).Register(15, 0x02)
            .Words(0x4BF9, 0x00C0, 0x0000)
            .VramWrite(0x40).Words(0x3ABC, 0x1234, 0x72FF, 0x23C1, 0x00C0, 0x0000, 0x40F9, 0x00FF, 0x0000)
            .CramWrite(0x00).DataFromRom(0x0EEE, 0x00E0, 0x0E00)
            .Words(0x33FC, 0x0000, 0x00C0, 0x0000, 0x40F9, 0x00FF, 0x0002)
            .Words(0x33FC, 0x5555, 0x00C0, 0x0002)
            .Words(0x203C, 0x6000, 0x0000, 0x23C0, 0x00C0, 0x0004).Data(0xBEEF)
            .WaitFrames(1)
            .VsramWrite(0x00).Data(0x0010)
            .Register(15, 0x02).Data(0x7777)
            .Build();
        var source = new RoutineWriter().Write(new RoutineDiscovery().Discover(rom), "RecompiledProgram");

        var recompiledWrites = new List<string>();
        var interpretedWrites = new List<string>();

        // Act
        var recompiled = new ConsoleProgram().RunFrames(rom, 3, console => console.Bus.PortWritten = write => recompiledWrites.Add(write.ToString()));
        var interpreted = new ConsoleProgram().RunFrames(rom, 3, machine => new GenesisRecompiler.Comparator.InterpretedProgram(machine),
            console => console.Bus.PortWritten = write => interpretedWrites.Add(write.ToString()), _ => { });

        // Assert
        source.Should().Contain("machine.WriteVideoData(RecompiledSize.Word, machine.Immediate(0x1234), machine.Indirect(5));")
            .And.Contain("machine.WriteVideoData(RecompiledSize.Long, machine.Data(1));")
            .And.Contain("machine.WriteVideoData(RecompiledSize.Word, machine.PostIncrement(0, RecompiledSize.Word));")
            .And.Contain("machine.WriteVideoData(RecompiledSize.Word, machine.Immediate(0xBEEF));")
            .And.Contain("machine.Move(RecompiledSize.Word, machine.Immediate(0x5555), machine.Absolute(VideoPorts.DataMirror));");
        var video = recompiled.VideoMemory;
        var reference = interpreted.VideoMemory;
        Enumerable.Range(0, 0x10000).Select(video.ReadVram).Should().Equal(Enumerable.Range(0, 0x10000).Select(reference.ReadVram));
        Enumerable.Range(0, 64).Select(index => video.ReadCram(index * 2)).Should().Equal(Enumerable.Range(0, 64).Select(index => reference.ReadCram(index * 2)));
        Enumerable.Range(0, 40).Select(index => video.ReadVsram(index * 2)).Should().Equal(Enumerable.Range(0, 40).Select(index => reference.ReadVsram(index * 2)));
        Enumerable.Range(0, 24).Select(register => video.ReadRegister(register)).Should().Equal(Enumerable.Range(0, 24).Select(register => reference.ReadRegister(register)));
        recompiled.Bus.Ram.Should().Equal(interpreted.Bus.Ram);
        recompiledWrites.Should().HaveCountGreaterThan(20).And.Equal(interpretedWrites);
        recompiled.Machine.DataRegisters.Should().Equal(interpreted.Machine.DataRegisters);
        recompiled.Machine.AddressRegisters.Should().Equal(interpreted.Machine.AddressRegisters);
        recompiled.Machine.Status.Should().Be(interpreted.Machine.Status);
        Enumerable.Range(0x40, 6).Select(video.ReadVram).Should().Equal(0x12, 0x34, 0xFF, 0xFF, 0xFF, 0xFF);
        (video.ReadVram(0x2000), video.ReadVram(0x2001), video.ReadVsram(0)).Should().Be(((byte)0xBE, (byte)0xEF, (ushort)0x0010));
        new[] { 0, 2 }.Select(offset => recompiled.Bus.Ram[offset] << 8 | recompiled.Bus.Ram[offset + 1]).Should().Equal(0x2708, 0x2704);
    }
}
