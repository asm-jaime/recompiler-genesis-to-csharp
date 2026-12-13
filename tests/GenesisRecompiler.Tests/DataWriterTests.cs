using FluentAssertions;
using GenesisRecompiler.Discovery;
using GenesisRecompiler.Runtime;
using GenesisRecompiler.Tests.Programs;
using GenesisRecompiler.Writing;

namespace GenesisRecompiler.Tests;

public sealed class DataWriterTests
{
    [Test]
    public void inline_tables_should_keep_signed_word_indexes_and_each_fields_displacement()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x227C, 0x00FF, 0x4000, 0x323C, 0xFFFF, 0xE749, 0x33BC, 0x1234, 0x1002)
            .Words(0x212, 0x13BC, 0x0056, 0x1005, 0x3439, 0x00FF, 0x3FFA, 0x1639, 0x00FF, 0x3FFD, 0x4E75);

        // Act
        var files = new RoutineWriter().WriteFiles(new RoutineDiscovery().Discover(rom.Bytes), "RecompiledProgram");
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        files.Keys.Should().Contain("Data/Table4000.cs");
        files["Data/Table4000.cs"].Should().Contain("Stride = 8").And.Contain("public ushort Word02").And.Contain("public byte Byte05");
        files["Behaviour/Table4000Operations.cs"].Should().Contain("Table4000.At(machine.Indexed(1, 0, 1, false).Address).Word02Location");
        outcome.Difference.Should().BeNull();
        outcome.Registers[2].Should().Be(0x1234);
        outcome.Registers[3].Should().Be(0x56);
    }

    [Test]
    public void inline_tables_should_follow_multiply_and_address_addition_through_a_register_copy()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x7403, 0xC4FC, 0x000A, 0x41F9, 0x00FF, 0x1200, 0xD1C2, 0x2248)
            .Words(0x210, 0x337C, 0x1357, 0x0004, 0x3039, 0x00FF, 0x1222, 0x4E75);

        // Act
        var source = new RoutineWriter().Write(new RoutineDiscovery().Discover(rom.Bytes), "RecompiledProgram");
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        source.Should().Contain("Stride = 10").And.Contain("Table1200.At(machine.AddressRegisters[1]).Word04Location");
        outcome.Difference.Should().BeNull();
        outcome.Registers[0].Should().Be(0x1357);
    }

    [Test]
    public void inline_tables_should_count_the_pc_displacement_once_and_use_the_full_long_index()
    {
        // Arrange
        var rom = new HandAssembledRom(0x10400)
            .Long(4, 0x200)
            .Words(0x200, 0x243C, 0x0000, 0x8000, 0xD482, 0x303B, 0x2876, 0x4E75)
            .Words(0x280, 0x1234)
            .Words(0x10280, 0x7654);

        // Act
        var source = new RoutineWriter().Write(new RoutineDiscovery().Discover(rom.Bytes), "RecompiledProgram");
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        source.Should().Contain("RomTable000280.At(machine.ProgramIndexed(0x280, 2, true).Address).Word00Location");
        outcome.Difference.Should().BeNull();
        outcome.Registers[0].Should().Be(0x7654);
    }

    [Test]
    public void data_views_should_read_and_edit_the_original_ram_with_the_machine_byte_order()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Long(0x78, 0x240)
            .Words(0x200, 0x31C0, 0x9010, 0x21C1, 0x9012, 0x4E75)
            .Words(0x240, 0x3038, 0x9010, 0x2238, 0x9012, 0x4E75);
        var source = new RoutineWriter().Write(new RoutineDiscovery().Discover(rom.Bytes), "RecompiledProgram");
        var machine = new RecompiledMachine(new GenesisMemory(rom.Bytes, new byte[65536]));
        var program = new InMemoryCompiler().Compile(source).GetType("RecompiledProgram")!;
        var instance = Activator.CreateInstance(program, machine);

        // Act
        var view = program.GetProperty("Ram9010")!.GetValue(instance)!;
        view.GetType().GetProperty("Word00")!.SetValue(view, (ushort)0x1234);
        machine.WriteMemory(0xFF9012, RecompiledSize.Long, 0x89ABCDEF);

        // Assert
        machine.ReadMemory(0xFF9010, RecompiledSize.Byte).Should().Be(0x12);
        machine.ReadMemory(0xE09011, RecompiledSize.Byte).Should().Be(0x34);
        view.GetType().GetProperty("Long02")!.GetValue(view).Should().Be(0x89ABCDEFu);
    }

    [Test]
    public void regenerating_a_project_should_only_compile_current_groups_and_preserve_old_files()
    {
        // Arrange
        var folder = Directory.CreateTempSubdirectory();
        var writer = new ProjectWriter();
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Long(0x78, 0x240)
            .Words(0x200, 0x31C0, 0x9010, 0x21C1, 0x9012, 0x4E75)
            .Words(0x240, 0x3038, 0x9010, 0x2238, 0x9012, 0x4E75);
        var initial = writer.Write(rom.Bytes, folder.FullName, null, new Dictionary<string, string>());
        var previous = File.ReadAllText(initial.ProjectFile);

        // Act
        var updated = writer.Write(rom.Words(0x200, 0x4E75).Bytes, folder.FullName, null, new Dictionary<string, string>());
        var current = File.ReadAllText(updated.ProjectFile);

        // Assert
        File.Exists(Path.Combine(folder.FullName, "Recompiled", "Behaviour", "Ram9010Operations.cs")).Should().BeTrue();
        folder.Delete(true);
        previous.Should().Contain("Recompiled/Behaviour/Ram9010Operations.cs");
        current.Should().Contain("Compile Remove=").And.NotContain("Ram9010Operations.cs");
    }

    [Test]
    public void table_writer_should_keep_the_live_record_pointer_and_reset_it_after_calls_and_joins()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x7002, 0x6100, 0x005C, 0x2040, 0x317C, 0x0037, 0x0004, 0x3228, 0x0004)
            .Words(0x212, 0x6100, 0x006C, 0x3428, 0x0004, 0x7002, 0x6100, 0x0042, 0x2040, 0x6602, 0x4E71, 0x3628, 0x0004, 0x4E75)
            .Words(0x260, 0xC0FC, 0x0014, 0x0680, 0x00FF, 0x4000, 0x4E75)
            .Words(0x280, 0x4E75);

        // Act
        var source = new RoutineWriter().Write(new RoutineDiscovery().Discover(rom.Bytes), "RecompiledProgram");
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        source.Should().Contain("class Table4000(").And.Contain("Stride = 20").And.Contain("class Table4000Operations(");
        source.Split("Table4000.At(machine.AddressRegisters[0]).Word04Location").Length.Should().Be(3);
        source.Split("machine.Displacement(0, 4)").Length.Should().Be(3);
        outcome.Difference.Should().BeNull();
        outcome.Registers[3].Should().Be(55);
    }

    [Test]
    public void table_writer_should_generate_read_only_rom_views_for_shifted_indexes()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x7001, 0x6100, 0x003C, 0x2240, 0x3211, 0x4E75)
            .Words(0x240, 0x207C, 0x0000, 0x0300, 0xE788, 0xD1C0, 0x2008, 0x4E75)
            .Words(0x308, 0x7643);

        // Act
        var files = new RoutineWriter().WriteFiles(new RoutineDiscovery().Discover(rom.Bytes), "RecompiledProgram");
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        files.Keys.Should().Contain("Data/RomTable000300.cs");
        files["Data/RomTable000300.cs"].Should().Contain("Stride = 8").And.Contain("public ushort Word00").And.NotContain("set =>");
        outcome.Difference.Should().BeNull();
        outcome.Registers[1].Should().Be(0x7643);
    }

    [Test]
    public void project_writer_should_separate_typed_views_and_routines_with_shared_access()
    {
        // Arrange
        var folder = Directory.CreateTempSubdirectory();
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x702A, 0x33C0, 0x00FF, 0x1000, 0x13C0, 0x00FF, 0x1002)
            .Words(0x20E, 0x33C0, 0x00FF, 0x2000, 0x23C0, 0x00FF, 0x2002, 0x6100, 0x0024, 0x6100, 0x0040, 0x4E75)
            .Words(0x240, 0x3239, 0x00FF, 0x1000, 0x1239, 0x00FF, 0x1002, 0x4E75)
            .Words(0x260, 0x3439, 0x00FF, 0x2000, 0xD4B9, 0x00FF, 0x2002, 0x4E75);

        // Act
        var project = new ProjectWriter().Write(rom.Bytes, folder.FullName, null, new Dictionary<string, string>());
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        var sources = project.Files.ToDictionary(path => path, path => File.ReadAllText(Path.Combine(folder.FullName, path)));
        folder.Delete(true);
        project.DataGroups.Should().Be(2);
        project.GroupedRoutines.Should().Be(3);
        project.SharedRoutines.Should().Be(1);
        sources.Keys.Should().Contain(["Recompiled/Data/Ram1000.cs", "Recompiled/Data/Ram2000.cs",
            "Recompiled/Behaviour/Ram1000Operations.cs", "Recompiled/Behaviour/Ram2000Operations.cs", "Recompiled/Behaviour/SharedOperations.cs"]);
        sources["Recompiled/Data/Ram1000.cs"].Should().Contain("public ushort Word00").And.Contain("public byte Byte02").And.NotContain("void Routine");
        sources["Recompiled/Behaviour/Ram1000Operations.cs"].Should().Contain("class Ram1000Operations").And.Contain("void Routine000240()")
            .And.Contain("Ram1000.Word00Location").And.NotContain("0xFF1000");
        sources["Recompiled/Behaviour/SharedOperations.cs"].Should().Contain("void Routine000200()")
            .And.Contain("Ram1000.Byte02Location").And.Contain("Ram2000.Long02Location");
        sources.Values.Count(source => source.Contains("void Routine000200()")).Should().Be(1);
        outcome.Difference.Should().BeNull();
        outcome.Registers[2].Should().Be(84);
    }
}
