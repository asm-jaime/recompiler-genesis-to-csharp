using FluentAssertions;
using GenesisRecompiler.Decoding;
using GenesisRecompiler.Discovery;
using GenesisRecompiler.Writing;

namespace GenesisRecompiler.Tests;

public sealed class InstructionWriterTests
{
    [Test]
    public void instruction_writer_should_keep_all_32_bits_of_a_short_absolute_address()
    {
        // Arrange
        var instruction = new InstructionDecoder().Decode(new ProgramMemory(0x100, 0x41F8, 0xE4E5), 0x100);

        // Act
        var statements = new InstructionWriter("machine").Write(instruction, new Vectors.VectorTransfer());

        // Assert
        statements[0].Should().Be("machine.LoadEffectiveAddress(machine.Absolute(0xFFFFE4E5), 0);");
    }

    [Test]
    public void instruction_writer_should_refuse_a_branch_to_an_odd_address()
    {
        // Arrange
        var instruction = new InstructionDecoder().Decode(new ProgramMemory(0x100, 0x612B), 0x100);

        // Act
        var write = () => new InstructionWriter("machine").Write(instruction, new Vectors.VectorTransfer());

        // Assert
        write.Should().Throw<RecompilerGap>().WithMessage("*odd address 00012D*");
    }

    [Test]
    public void instruction_writer_should_name_the_video_control_port()
    {
        // Arrange
        var instruction = new InstructionDecoder().Decode(new ProgramMemory(0x100, 0x33C1, 0x00C0, 0x0004), 0x100);

        // Act
        var statements = new InstructionWriter("machine").Write(instruction, new Vectors.VectorTransfer());

        // Assert
        statements[0].Should().Be("machine.Move(RecompiledSize.Word, machine.Data(1), machine.Absolute(VideoPorts.Control));");
    }

    [Test]
    public void instruction_writer_should_name_the_video_data_counter_and_sound_ports_and_their_mirrors()
    {
        // Arrange
        var words = new ushort[]
        {
            0x33C0, 0x00C0, 0x0000,
            0x33C0, 0x00C0, 0x0002,
            0x23C0, 0x00C0, 0x0006,
            0x3039, 0x00C0, 0x0008,
            0x1039, 0x00C0, 0x0009,
            0x3039, 0x00C0, 0x000E,
            0x13C0, 0x00C0, 0x0011,
            0x33C0, 0x00C0, 0x0020
        };
        var memory = new ProgramMemory(0x100, words);

        // Act
        var statements = Enumerable.Range(0, 8)
            .Select(index => new InstructionWriter("machine").Write(new InstructionDecoder().Decode(memory, (uint)(0x100 + index * 6)), new Vectors.VectorTransfer())[0])
            .ToList();

        // Assert
        statements.Should().Equal(
            "machine.WriteVideoData(RecompiledSize.Word, machine.Data(0));",
            "machine.Move(RecompiledSize.Word, machine.Data(0), machine.Absolute(VideoPorts.DataMirror));",
            "machine.Move(RecompiledSize.Long, machine.Data(0), machine.Absolute(VideoPorts.ControlMirror));",
            "machine.Move(RecompiledSize.Word, machine.Absolute(VideoPorts.Counter), machine.Data(0));",
            "machine.Move(RecompiledSize.Byte, machine.Absolute(VideoPorts.Counter + 1), machine.Data(0));",
            "machine.Move(RecompiledSize.Word, machine.Absolute(VideoPorts.CounterThirdMirror), machine.Data(0));",
            "machine.Move(RecompiledSize.Byte, machine.Data(0), machine.Absolute(VideoPorts.Psg));",
            "machine.Move(RecompiledSize.Word, machine.Data(0), machine.Absolute(0xC00020));");
    }

    [Test]
    public void instruction_writer_should_name_a_video_port_loaded_into_an_address_register()
    {
        // Arrange
        var memory = new ProgramMemory(0x100, 0x207C, 0x00C0, 0x0004, 0x43F9, 0x00C0, 0x0000, 0x247C, 0x00FF, 0x0004);

        // Act
        var moved = new InstructionWriter("machine").Write(new InstructionDecoder().Decode(memory, 0x100), new Vectors.VectorTransfer());
        var loaded = new InstructionWriter("machine").Write(new InstructionDecoder().Decode(memory, 0x106), new Vectors.VectorTransfer());
        var other = new InstructionWriter("machine").Write(new InstructionDecoder().Decode(memory, 0x10C), new Vectors.VectorTransfer());

        // Assert
        moved[0].Should().Be("machine.MoveAddress(RecompiledSize.Long, machine.Immediate(VideoPorts.Control), 0);");
        loaded[0].Should().Be("machine.LoadEffectiveAddress(machine.Absolute(VideoPorts.Data), 1);");
        other[0].Should().Be("machine.MoveAddress(RecompiledSize.Long, machine.Immediate(0xFF0004), 2);");
    }

    [Test]
    public void instruction_writer_should_write_a_register_write_as_a_named_video_command()
    {
        // Arrange
        var memory = new ProgramMemory(0x100, 0x33FC, 0x8164, 0x00C0, 0x0004, 0x33FC, 0x8F02, 0x00C0, 0x0006);

        // Act
        var control = Write(memory, 0x100);
        var mirror = Write(memory, 0x108);

        // Assert
        control.Should().Be("machine.SetVideoRegister(VideoRegister.ModeSet2, 0x64);");
        mirror.Should().Be("machine.SetVideoRegister(VideoRegister.AutoIncrement, 0x02, machine.Absolute(VideoPorts.ControlMirror));");
    }

    [Test]
    public void instruction_writer_should_write_an_address_and_a_dma_start_as_named_video_commands()
    {
        // Arrange
        var memory = new ProgramMemory(0x100,
            0x23FC, 0x4000, 0x0003, 0x00C0, 0x0004,
            0x23FC, 0xC000, 0x0000, 0x00C0, 0x0004,
            0x23FC, 0x4000, 0x0080, 0x00C0, 0x0004,
            0x23FC, 0x0000, 0x00C0, 0x00C0, 0x0004);

        // Act
        var statements = Enumerable.Range(0, 4).Select(index => Write(memory, (uint)(0x100 + index * 10))).ToList();

        // Assert
        statements.Should().Equal(
            "machine.SetVideoAddress(VideoAccess.VramWrite, 0xC000);",
            "machine.SetVideoAddress(VideoAccess.CramWrite, 0x0000);",
            "machine.SetVideoAddress(VideoAccess.VramDma, 0x0000);",
            "machine.SetVideoAddress(VideoAccess.VramCopy, 0x0000);");
    }

    [Test]
    public void instruction_writer_should_leave_a_computed_or_unknown_control_value_as_a_move()
    {
        // Arrange
        var memory = new ProgramMemory(0x100,
            0x33C0, 0x00C0, 0x0004,
            0x33FC, 0x4000, 0x00C0, 0x0004,
            0x23FC, 0x8F02, 0x8164, 0x00C0, 0x0004,
            0x23FC, 0x4000, 0x1003, 0x00C0, 0x0004,
            0x33FC, 0xA164, 0x00C0, 0x0004);

        // Act
        var statements = new[] { 0x100u, 0x106u, 0x10Eu, 0x118u, 0x122u }.Select(address => Write(memory, address)).ToList();

        // Assert
        statements.Should().Equal(
            "machine.Move(RecompiledSize.Word, machine.Data(0), machine.Absolute(VideoPorts.Control));",
            "machine.Move(RecompiledSize.Word, machine.Immediate(0x4000), machine.Absolute(VideoPorts.Control));",
            "machine.Move(RecompiledSize.Long, machine.Immediate(0x8F028164), machine.Absolute(VideoPorts.Control));",
            "machine.Move(RecompiledSize.Long, machine.Immediate(0x40001003), machine.Absolute(VideoPorts.Control));",
            "machine.Move(RecompiledSize.Word, machine.Immediate(0xA164), machine.Absolute(VideoPorts.Control));");
    }

    [Test]
    public void instruction_writer_should_write_a_named_video_command_through_an_address_register_holding_the_control_port()
    {
        // Arrange
        var memory = new ProgramMemory(0x100, 0x3CBC, 0x8164, 0x2CBC, 0x4000, 0x0003);
        var registers = new AddressRegisterValues();
        registers.Update(new InstructionDecoder().Decode(new ProgramMemory(0x200, 0x4DF9, 0x00C0, 0x0004), 0x200), 0xC00004);

        // Act
        var register = new InstructionWriter("machine").Write(new InstructionDecoder().Decode(memory, 0x100), new Vectors.VectorTransfer(), registers)[0];
        var address = new InstructionWriter("machine").Write(new InstructionDecoder().Decode(memory, 0x104), new Vectors.VectorTransfer(), registers)[0];
        var unknown = Write(memory, 0x100);

        // Assert
        register.Should().Be("machine.SetVideoRegister(VideoRegister.ModeSet2, 0x64, machine.Indirect(6));");
        address.Should().Be("machine.SetVideoAddress(VideoAccess.VramWrite, 0xC000, machine.Indirect(6));");
        unknown.Should().Be("machine.Move(RecompiledSize.Word, machine.Immediate(0x8164), machine.Indirect(6));");
    }

    [Test]
    public void instruction_writer_should_lower_an_address_command_and_its_data_writes()
    {
        // Arrange
        var memory = new ProgramMemory(0x100,
            0x23FC, 0xC000, 0x0000, 0x00C0, 0x0004,
            0x33FC, 0x0EEE, 0x00C0, 0x0000,
            0x33C0, 0x00C0, 0x0000,
            0x23D8, 0x00C0, 0x0000,
            0x3A81,
            0x13C0, 0x00C0, 0x0000);
        var registers = new AddressRegisterValues();
        registers.Update(new InstructionDecoder().Decode(new ProgramMemory(0x200, 0x4BF9, 0x00C0, 0x0000), 0x200), 0xC00000);

        // Act
        var statements = new[] { 0x100u, 0x10Au, 0x112u, 0x118u, 0x11Eu, 0x120u }
            .Select(address => new InstructionWriter("machine").Write(new InstructionDecoder().Decode(memory, address), new Vectors.VectorTransfer(), registers)[0])
            .ToList();
        var unknown = Write(memory, 0x11E);

        // Assert
        statements.Should().Equal(
            "machine.SetVideoAddress(VideoAccess.CramWrite, 0x0000);",
            "machine.WriteVideoData(RecompiledSize.Word, machine.Immediate(0xEEE));",
            "machine.WriteVideoData(RecompiledSize.Word, machine.Data(0));",
            "machine.WriteVideoData(RecompiledSize.Long, machine.PostIncrement(0, RecompiledSize.Long));",
            "machine.WriteVideoData(RecompiledSize.Word, machine.Data(1), machine.Indirect(5));",
            "machine.Move(RecompiledSize.Byte, machine.Data(0), machine.Absolute(VideoPorts.Data));");
        unknown.Should().Be("machine.Move(RecompiledSize.Word, machine.Data(1), machine.Indirect(5));");
    }

    [Test]
    public void instruction_writer_should_name_the_sound_ports_and_lower_fm_and_psg_writes()
    {
        // Arrange
        var memory = new ProgramMemory(0x100, 0x13FC, 0x0028, 0x00A0, 0x4000, 0x13C1, 0x00A0, 0x4001,
            0x13FC, 0x009F, 0x00C0, 0x0011, 0x1039, 0x00A0, 0x4000);

        // Act
        var statements = new uint[] { 0x100, 0x108, 0x10E, 0x116 }.Select(address => Write(memory, address));

        // Assert
        statements.Should().Equal(
            "machine.SelectFmRegister(0, machine.Immediate(0x28));",
            "machine.SetFmRegister(0, machine.Data(1));",
            "machine.WritePsg(machine.Immediate(0x9F));",
            "machine.Move(RecompiledSize.Byte, machine.Absolute(SoundPorts.FmAddress), machine.Data(0));");
    }

    private string Write(ProgramMemory memory, uint address)
    {
        return new InstructionWriter("machine").Write(new InstructionDecoder().Decode(memory, address), new Vectors.VectorTransfer())[0];
    }
}
