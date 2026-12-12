using FluentAssertions;
using GenesisRecompiler.Runtime.Hardware;
using GenesisRecompiler.Tests.Programs;

namespace GenesisRecompiler.Tests;

public sealed class Z80ProgramTests
{
    [Test]
    public void z80_programs_should_track_executed_uploads_across_resets_and_ignore_mailbox_writes()
    {
        // Arrange
        var programs = new Z80Programs();
        var first = new byte[] { 0x3E, 0x9F, 0x32, 0x11, 0x7F, 0x76, 0xCD };
        var program = Upload(new VideoPortProgram(), first).WaitFrames(1);
        var rom = Upload(program, [0xC3, 0x04, 0x00, 0xAA, 0x76]).Build();

        // Act
        var console = new ConsoleProgram().RunFrames(rom, 4, target => target.UseZ80Programs(programs));

        // Assert
        programs.Resets.Should().BeGreaterThanOrEqualTo(2);
        programs.Executed.Should().HaveCount(2);
        programs.Executed[0].Original.Should().Equal(first);
        programs.Executed[0].Instructions.Keys.Should().Equal(0, 2, 5);
        programs.Executed[0].Instructions[2].Should().Be(Z80Access.Psg);
        programs.Executed[1].Instructions.Keys.Should().Equal(0, 4);
        console.Bus.Z80Ram[0x100].Should().Be(0x12);
    }

    private VideoPortProgram Upload(VideoPortProgram program, byte[] bytes)
    {
        program.Words(0x33FC, 0x0100, 0x00A1, 0x1100, 0x33FC, 0x0100, 0x00A1, 0x1200);
        for (var address = 0; address < bytes.Length; address++)
        {
            program.Words(0x13FC, bytes[address], 0x00A0, (ushort)address);
        }

        return program.Words(0x13FC, 0x0012, 0x00A0, 0x0100)
            .Words(0x33FC, 0x0000, 0x00A1, 0x1200, 0x33FC, 0x0000, 0x00A1, 0x1100, 0x33FC, 0x0100, 0x00A1, 0x1200);
    }
}
