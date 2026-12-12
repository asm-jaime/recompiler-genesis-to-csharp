using FluentAssertions;
using GenesisRecompiler.Tests.Programs;

namespace GenesisRecompiler.Tests;

public sealed class ExceptionTests
{
    [Test]
    public void trap_should_stack_user_status_and_next_pc_on_the_supervisor_stack_and_return_through_rte()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x200)
            .Long(0xBC, 0x240)
            .Long(0x80, 0x260)
            .Words(0x200, 0x207C, 0x00FF, 0x1000, 0x4E60, 0x46FC, 0x0015, 0x4E4F)
            .Words(0x20E, 0x40C0, 0x220F, 0x4E40, 0x4E75)
            .Words(0x240, 0x3417, 0x262F, 0x0002, 0x280F, 0x4E73)
            .Words(0x260, 0x0057, 0x2000, 0x4E73);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        outcome.Registers[0].Should().Be(0x0015u);
        outcome.Registers[1].Should().Be(0xFF1000u);
        outcome.Registers[2].Should().Be(0x0015u);
        outcome.Registers[3].Should().Be(0x20Eu);
        outcome.Registers[4].Should().Be(0xFFFDF6u);
    }

    [Test]
    public void trapv_should_enter_vector_seven_only_when_overflow_is_set()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x200)
            .Long(0x1C, 0x240)
            .Words(0x200, 0x4E76, 0x44FC, 0x0002, 0x4E76, 0x40C1, 0x4E75)
            .Words(0x240, 0x5280, 0x242F, 0x0002, 0x4E73);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        outcome.Registers[0].Should().Be(1u);
        outcome.Registers[1].Should().Be(0x2702u);
        outcome.Registers[2].Should().Be(0x208u);
    }
}
