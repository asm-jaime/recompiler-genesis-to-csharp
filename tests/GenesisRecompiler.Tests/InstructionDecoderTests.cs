using FluentAssertions;
using GenesisRecompiler.Decoding;
using GenesisRecompiler.Tests.Vectors;

namespace GenesisRecompiler.Tests;

public sealed class InstructionDecoderTests
{
    [Test]
    public void decoder_should_name_every_sampled_vector_instruction_like_the_vector()
    {
        // Arrange
        var notation = new VectorNotation();
        var decoder = new InstructionDecoder();
        var differences = new List<string>();

        // Act
        foreach (var vector in new VectorSamples().Read())
        {
            var memory = new VectorMemory(vector.Initial);
            var decoded = notation.Format(decoder.Decode(memory, memory.InstructionAddress));
            if (decoded != notation.Text(vector.Name))
            {
                differences.Add($"{vector.Name} decoded as {decoded}");
            }
        }

        // Assert
        differences.Should().BeEmpty();
    }

    [Test]
    public void decoder_should_read_immediate_and_absolute_long_extension_words_in_order()
    {
        // Arrange
        var memory = new ProgramMemory(0x1000, 0x23FC, 0x1234, 0x5678, 0x00FF, 0x0000);

        // Act
        var instruction = new InstructionDecoder().Decode(memory, 0x1000);

        // Assert
        instruction.Should().Be(new Instruction(0x1000, 10, Operation.Move, OperandSize.Long,
            new Operand(AddressingMode.Immediate, Value: 0x12345678), new Operand(AddressingMode.AbsoluteLong, Value: 0x00FF0000)));
    }

    [Test]
    public void decoder_should_compute_branch_targets_from_the_word_after_the_opcode()
    {
        // Arrange
        var memory = new ProgramMemory(0x2000, 0x66FE, 0x6000, 0x0010, 0x51C8, 0xFFFE, 0x6100, 0xFFF6);
        var decoder = new InstructionDecoder();

        // Act
        var shortBranch = decoder.Decode(memory, 0x2000);
        var wordBranch = decoder.Decode(memory, 0x2002);
        var loop = decoder.Decode(memory, 0x2006);
        var call = decoder.Decode(memory, 0x200A);

        // Assert
        (shortBranch.Operation, shortBranch.Condition, shortBranch.Target, shortBranch.Length).Should().Be((Operation.Branch, Condition.NotEqual, 0x2000u, 2));
        (wordBranch.Condition, wordBranch.Target, wordBranch.Length).Should().Be((Condition.True, 0x2014u, 4));
        (loop.Operation, loop.Condition, loop.Target, loop.Destination).Should().Be((Operation.DecrementAndBranch, Condition.False, 0x2006u, new Operand(AddressingMode.DataRegister, 0)));
        (call.Operation, call.Target).Should().Be((Operation.BranchToSubroutine, 0x2002u));
    }

    [Test]
    public void decoder_should_resolve_program_relative_addresses_from_the_extension_word()
    {
        // Arrange
        var memory = new ProgramMemory(0x3000, 0x41FA, 0x0010, 0x4EFB, 0x8802);
        var decoder = new InstructionDecoder();

        // Act
        var load = decoder.Decode(memory, 0x3000);
        var jump = decoder.Decode(memory, 0x3004);

        // Assert
        load.Source.Should().Be(new Operand(AddressingMode.ProgramDisplacement, 0, 0x10, Value: 0x3012));
        jump.Source.Should().Be(new Operand(AddressingMode.ProgramIndexed, 0, 2, 8, true, 0x3008));
    }

    [Test]
    public void decoder_should_read_the_register_mask_of_move_multiple()
    {
        // Arrange
        var memory = new ProgramMemory(0x4000, 0x48E7, 0xFFFE, 0x4CDF, 0x7FFF);
        var decoder = new InstructionDecoder();

        // Act
        var save = decoder.Decode(memory, 0x4000);
        var restore = decoder.Decode(memory, 0x4004);

        // Assert
        (save.Data, save.Source, save.Destination).Should().Be((0xFFFE, null, new Operand(AddressingMode.PreDecrement, 7)));
        (restore.Data, restore.Source, restore.Destination).Should().Be((0x7FFF, new Operand(AddressingMode.PostIncrement, 7), null));
    }

    [Test]
    public void decoder_should_call_invalid_addressing_illegal()
    {
        // Arrange
        var memory = new ProgramMemory(0x5000, 0x1008, 0x41C0, 0x4AFC, 0x5048);
        var decoder = new InstructionDecoder();

        // Act
        var operations = new[] { 0x5000u, 0x5002u, 0x5004u, 0x5006u }.Select(address => decoder.Decode(memory, address).Operation);

        // Assert
        operations.Should().Equal(Operation.Illegal, Operation.Illegal, Operation.Illegal, Operation.AddQuick);
    }
}
