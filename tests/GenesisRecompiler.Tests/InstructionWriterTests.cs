using FluentAssertions;
using GenesisRecompiler.Decoding;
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
}
