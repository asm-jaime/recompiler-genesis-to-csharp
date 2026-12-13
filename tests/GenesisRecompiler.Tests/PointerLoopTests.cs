using FluentAssertions;
using GenesisRecompiler.Discovery;
using GenesisRecompiler.Runtime;
using GenesisRecompiler.Tests.Programs;
using GenesisRecompiler.Writing;

namespace GenesisRecompiler.Tests;

public sealed class PointerLoopTests
{
    [Test]
    public void pointer_loop_should_expose_only_the_walked_bytes_of_each_live_record()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x7001, 0x6100, 0x003C, 0x2440, 0x7204, 0x161A, 0x51C9, 0xFFFC, 0x4E75)
            .Words(0x240, 0xC0FC, 0x0008, 0x0680, 0x00FF, 0x3000, 0x4E75);
        var source = new RoutineSourceWriter().Write(new GenesisPipeline().Compile(rom.Bytes), "RecompiledProgram");
        var machine = new RecompiledMachine(new GenesisMemory(rom.Bytes, new byte[65536]));
        dynamic program = Activator.CreateInstance(new InMemoryCompiler().Compile(source).GetType("RecompiledProgram")!, machine)!;

        // Act
        var record = program.Table3000.Entry(1u);
        record[4] = (byte)0x67;
        machine.WriteMemory(0xFF3008, RecompiledSize.Byte, 0x89);
        Action before = () => record[-1] = (byte)0;
        Action after = () => record[5] = (byte)0;

        // Assert
        machine.ReadMemory(0xFF300C, RecompiledSize.Byte).Should().Be(0x67);
        ((byte)record[0]).Should().Be(0x89);
        before.Should().Throw<ArgumentOutOfRangeException>();
        after.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Test]
    public void pointer_loop_should_preserve_indexed_fields_when_a_byte_scan_overlaps_them()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x7001, 0x6100, 0x003C, 0x2440, 0x342A, 0x0002, 0x7204)
            .Words(0x20E, 0x161A, 0x51C9, 0xFFFC, 0x4E75)
            .Words(0x240, 0xC0FC, 0x0008, 0x0680, 0x00FF, 0x3000, 0x4E75);

        // Act
        var result = new GenesisPipeline().Compile(rom.Bytes);

        // Assert
        result.Analysis.Groups.Should().ContainSingle().Which.Fields.Should().ContainSingle().Which.Offset.Should().Be(2);
    }

    [Test]
    public void pointer_loop_should_keep_indexed_words_when_a_bulk_fill_writes_longwords()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x207C, 0x00FF, 0x1000, 0x7403, 0x20FC, 0x1357, 0x2468, 0x51CA, 0xFFF8)
            .Words(0x212, 0x207C, 0x00FF, 0x1000, 0x7201, 0xD241, 0x3030, 0x1000, 0x4E75);

        // Act
        var source = new RoutineWriter().Write(new RoutineDiscovery().Discover(rom.Bytes), "RecompiledProgram");
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        source.Should().Contain("Stride = 2").And.Contain("Table1000.At(machine.Indexed(0, 0, 1, false).Address).Word00Location");
        source.Should().Contain("machine.PostIncrement(0, RecompiledSize.Long)").And.NotContain("Long00Location");
        outcome.Difference.Should().BeNull();
        outcome.Registers[0].Should().Be(0x2468);
    }

    [Test]
    public void pointer_loop_should_reject_unproven_counts_conditional_steps_and_alternate_entries()
    {
        // Arrange
        var roms = new[]
        {
            new HandAssembledRom(0x400).Long(4, 0x200)
                .Words(0x200, 0x207C, 0x00FF, 0x1000, 0x3218, 0x51CA, 0xFFFC, 0x4E75),
            new HandAssembledRom(0x400).Long(4, 0x200)
                .Words(0x200, 0x207C, 0x00FF, 0x2000, 0x7403, 0x3418, 0x51CA, 0xFFFC, 0x4E75),
            new HandAssembledRom(0x400).Long(4, 0x200)
                .Words(0x200, 0x207C, 0x00FF, 0x3000, 0x7403, 0x3210, 0x6602, 0x5488, 0x51CA, 0xFFF8, 0x4E75),
            new HandAssembledRom(0x400).Long(4, 0x200)
                .Words(0x200, 0x6608, 0x207C, 0x00FF, 0x4000, 0x7403, 0x3218, 0x51CA, 0xFFFC, 0x4E75),
            new HandAssembledRom(0x400).Long(4, 0x200)
                .Words(0x200, 0x207C, 0x00FF, 0x5000, 0x7403, 0x3210, 0x2041, 0x5488, 0x51CA, 0xFFF8, 0x4E75)
        };

        // Act
        var results = roms.Select(rom => new DataDiscovery().Discover(new RoutineDiscovery().Discover(rom.Bytes))).ToList();

        // Assert
        results.Should().OnlyContain(data => data.Groups.Count == 0);
    }

    [Test]
    public void pointer_loop_should_check_the_entire_walk_for_rom_code_and_memory_boundaries()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Long(0x78, 0x304)
            .Words(0x200, 0x207C, 0x0000, 0x0300, 0x227C, 0x0000, 0x03FC, 0x247C, 0x00FF, 0xFFFC, 0x7403)
            .Words(0x214, 0x3218, 0x3219, 0x321A, 0x51CA, 0xFFF8, 0x4E75)
            .Words(0x304, 0x4E73);

        // Act
        var data = new DataDiscovery().Discover(new RoutineDiscovery().Discover(rom.Bytes));

        // Assert
        data.Groups.Should().BeEmpty();
    }

    [Test]
    public void pointer_loop_should_use_the_record_step_and_keep_the_dbf_counter()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x41F9, 0x00FF, 0x1200, 0x7202)
            .Words(0x208, 0x3141, 0x0002, 0x117C, 0x0045, 0x0005, 0x5088, 0x51C9, 0xFFF2, 0x4E75);

        // Act
        var files = new RoutineWriter().WriteFiles(new RoutineDiscovery().Discover(rom.Bytes), "RecompiledProgram");
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        files.Keys.Should().Contain("Data/Table1200.cs");
        files["Data/Table1200.cs"].Should().Contain("Stride = 8").And.Contain("public ushort Word02").And.Contain("public byte Byte05");
        files["Behaviour/Table1200Operations.cs"].Should().Contain("Table1200.At(machine.AddressRegisters[0]).Word02Location");
        outcome.Difference.Should().BeNull();
        outcome.Registers[1].Should().Be(0xFFFF);
        outcome.Registers[8].Should().Be(0xFF1218);
    }

    [Test]
    public void pointer_loop_should_increment_each_operand_once_when_copying_multiple_fields()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x207C, 0x0000, 0x0300, 0x227C, 0x00FF, 0x2000, 0x343C, 0x0001)
            .Words(0x210, 0x32D8, 0x22D8, 0x51CA, 0xFFFA, 0x2039, 0x00FF, 0x2008, 0x4E75)
            .Words(0x300, 0x1111, 0x2222, 0x3333, 0x4444, 0x5555, 0x6666);

        // Act
        var files = new RoutineWriter().WriteFiles(new RoutineDiscovery().Discover(rom.Bytes), "RecompiledProgram");
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        files.Keys.Should().Contain(["Data/RomTable000300.cs", "Data/Table2000.cs", "Behaviour/SharedOperations.cs"]);
        files["Data/RomTable000300.cs"].Should().Contain("Stride = 6").And.Contain("public uint Long02").And.NotContain("set =>");
        files["Data/Table2000.cs"].Should().Contain("Stride = 6").And.Contain("public uint Long02");
        files["Behaviour/SharedOperations.cs"].Should().Contain("machine.PostIncrement(0, RecompiledSize.Long)").And.Contain(".Long02Location");
        outcome.Difference.Should().BeNull();
        outcome.Registers[0].Should().Be(0x55556666);
        outcome.Registers[8].Should().Be(0x30C);
        outcome.Registers[9].Should().Be(0xFF200C);
    }

    [Test]
    public void pointer_loop_should_distinguish_a_byte_walk_from_the_enclosing_record_stride()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x7001, 0x6100, 0x003C, 0x2440, 0x4241, 0x600E)
            .Words(0x20C, 0x4A12, 0x6602, 0x5283, 0x5241, 0xD5FC, 0x0000, 0x0001)
            .Words(0x21A, 0x0C41, 0x0005, 0x65EC, 0x4E75)
            .Words(0x240, 0xC0FC, 0x0008, 0x0680, 0x00FF, 0x3000, 0x4E75);

        // Act
        var files = new RoutineWriter().WriteFiles(new RoutineDiscovery().Discover(rom.Bytes), "RecompiledProgram");
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        files.Keys.Should().Contain("Data/Table3000.cs");
        files["Data/Table3000.cs"].Should().Contain("Stride = 8").And.Contain("ByteCount = 5").And.Contain("public byte this[int index]");
        files["Behaviour/Table3000Operations.cs"].Should().Contain("Table3000.ByteAt(machine.AddressRegisters[2])");
        outcome.Difference.Should().BeNull();
        outcome.Registers[3].Should().Be(5);
        outcome.Registers[10].Should().Be(0xFF300D);
    }
}
