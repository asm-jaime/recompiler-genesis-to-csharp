using FluentAssertions;
using GenesisRecompiler.Host;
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

    [Test]
    public void z80_program_files_should_export_only_proven_instructions_and_preserve_edits()
    {
        // Arrange
        var folder = Directory.CreateTempSubdirectory();
        var programs = new Z80Programs();
        var files = new Z80ProgramFiles(folder.FullName, "test");
        var rom = Upload(new VideoPortProgram(), [0x3E, 0x9F, 0x32, 0x11, 0x7F, 0x76, 0xCD]).Build();
        new ConsoleProgram().RunFrames(rom, 2, target => target.UseZ80Programs(programs));

        // Act
        files.Write(programs);
        var path = Path.Combine(folder.FullName, "z80", "program-001.asm.txt");
        var listing = File.ReadAllText(path);
        File.WriteAllText(path, "edit");
        files.Write(programs);

        // Assert
        listing.Should().Contain("0000  ld a,$9F").And.Contain("0005  halt").And.Contain("0006  db $CD");
        File.ReadAllText(path).Should().Be("edit");
        File.ReadAllLines(Path.Combine(folder.FullName, "z80", "programs.txt")).Should().ContainSingle()
            .Which.Should().Contain(programs.Executed.Single().Identity);
        folder.Delete(true);
    }

    [Test]
    public void z80_program_files_should_assemble_only_matching_uploads_and_refuse_invalid_edits()
    {
        // Arrange
        var folder = Directory.CreateTempSubdirectory();
        var programs = new Z80Programs();
        var files = new Z80ProgramFiles(folder.FullName, "test");
        var rom = Upload(new VideoPortProgram(), [0x3E, 0x9F, 0x32, 0x11, 0x7F, 0x76, 0xCD]).Build();
        var runner = new ConsoleProgram();
        runner.RunFrames(rom, 2, target => target.UseZ80Programs(programs));
        files.Write(programs);
        var path = Path.Combine(folder.FullName, "z80", "program-001.asm.txt");
        var listing = File.ReadAllText(path);
        var writes = new List<ushort>();

        // Act
        void Run(byte[] source, Z80Programs resources)
        {
            runner.RunFrames(source, 2, target =>
            {
                target.UseZ80Programs(resources);
                target.Bus.PortWritten = write =>
                {
                    if (write.Device == "PSG")
                    {
                        writes.Add(write.Value);
                    }
                };
            });
        }

        var unchanged = files.Load();
        Run(rom, unchanged);
        File.WriteAllText(path, listing.Replace("ld a,$9F", "ld a,$92"));
        var edited = files.Load();
        Run(rom, edited);
        Run(Upload(new VideoPortProgram(), [0x3E, 0x9F, 0x32, 0x11, 0x7F, 0x76, 0xCC]).Build(), files.Load());
        Run(rom, new Z80ProgramFiles(folder.FullName, "other").Load());
        File.WriteAllText(path, listing.Replace("ld a,$9F", "nop"));
        Run(rom, files.Load());

        // Assert
        unchanged.Applied.Should().Be(1);
        edited.Applied.Should().Be(1);
        writes.Should().Equal(0x9F, 0x92, 0x9F, 0x9F, 0x9F);
        files.Refusals.Should().ContainSingle().Which.Should().Contain("program-001.asm.txt");
        folder.Delete(true);
    }

    [Test]
    public void game_host_should_preserve_z80_bytes_port_writes_and_pcm_unless_assembly_changes()
    {
        // Arrange
        var folder = Directory.CreateTempSubdirectory().FullName;
        var rom = Upload(new VideoPortProgram(), [0x21, 0x11, 0x7F, 0x36, 0x8D, 0x36, 0x05, 0x36, 0x92, 0x76]).Build();
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA1.HashData(rom));
        var host = new GameHost("Driver", hash, machine => new Comparator.InterpretedProgram(machine));
        var script = Path.Combine(folder, "script.txt");
        var game = Path.Combine(folder, "game.bin");
        var resources = Path.Combine(folder, "resources");
        var mix = Path.Combine(folder, "sound.wav");
        var assembly = Path.Combine(resources, "z80", "program-001.asm.txt");
        File.WriteAllBytes(game, rom);
        File.WriteAllText(script, "wait 4");

        // Act
        host.Main(["--extract", script, resources, game]);
        host.Main(["--script", script, folder, game]);
        var assembled = File.ReadAllBytes(mix);
        var writes = host.SoundWriteHash;
        var changed = host.ChangedPrograms;
        File.WriteAllText(assembly, File.ReadAllText(assembly).Replace("ld (hl),$92", "ld (hl),$9F"));
        host.Main(["--script", script, folder, game]);
        var edited = File.ReadAllBytes(mix);
        var editedWrites = host.SoundWriteHash;
        var edits = host.ChangedPrograms;
        host.Main(["--original", "--script", script, folder, game]);

        // Assert
        changed.Should().Be(0);
        edits.Should().Be(1);
        writes.Should().Be(host.SoundWriteHash);
        editedWrites.Should().NotBe(writes);
        assembled.Should().Equal(File.ReadAllBytes(mix));
        edited.Should().NotEqual(assembled);
        Directory.Delete(folder, true);
    }

    [Test]
    public void z80_listings_should_name_branch_targets_ports_and_ram_and_show_observed_reads()
    {
        // Arrange
        var folder = Directory.CreateTempSubdirectory();
        var programs = new Z80Programs();
        var files = new Z80ProgramFiles(folder.FullName, "test");
        var rom = Upload(new VideoPortProgram(),
        [
            0x31, 0x00, 0x1F, 0xCD, 0x09, 0x00, 0x18, 0x00, 0x76,
            0x3A, 0x00, 0x01, 0x32, 0x11, 0x7F, 0x3A, 0x20, 0x80, 0xC9
        ]).Build();
        var runner = new ConsoleProgram();
        runner.RunFrames(rom, 2, target => target.UseZ80Programs(programs));

        // Act
        files.Write(programs);
        var listing = File.ReadAllText(Path.Combine(folder.FullName, "z80", "program-001.asm.txt"));
        var loaded = files.Load();
        runner.RunFrames(rom, 2, target => target.UseZ80Programs(loaded));

        // Assert
        listing.Should().Contain("call routine_0009").And.Contain("jr location_0008")
            .And.Contain("ld a,(ram_0100)").And.Contain("ld (psg),a").And.Contain("68000 write at $0100")
            .And.Contain("bank read at $000020");
        files.Refusals.Should().BeEmpty();
        loaded.Applied.Should().Be(1);
        loaded.Changed.Should().Be(0);
        folder.Delete(true);
    }

    [Test]
    public void z80_programs_should_trace_mirrored_ram_execution_and_identify_fm_key_writes()
    {
        // Arrange
        var programs = new Z80Programs();
        var rom = Upload(new VideoPortProgram(),
        [
            0xC3, 0x03, 0x20, 0x3E, 0x28, 0x32, 0x00, 0x40, 0x3E, 0xF0, 0x32, 0x01, 0x40, 0x76
        ]).Build();

        // Act
        new ConsoleProgram().RunFrames(rom, 2, target => target.UseZ80Programs(programs));

        // Assert
        var instructions = programs.Executed.Single().Instructions;
        instructions.Keys.Should().Equal(0, 3, 5, 8, 10, 13);
        instructions[10].ToString().Should().Contain("FmKey");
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
