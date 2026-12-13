using FluentAssertions;
using GenesisRecompiler.Discovery;
using GenesisRecompiler.Tests.Programs;
using GenesisRecompiler.Writing;
using Recompiler.Core;

namespace GenesisRecompiler.Tests;

public sealed class PipelineTests
{
    [Test]
    public void project_writer_should_use_only_the_selected_passes()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x207C, 0x00FF, 0x1000, 0x7403, 0x30C2, 0x51CA, 0xFFFC)
            .Words(0x20E, 0x207C, 0x00FF, 0x2000, 0x7201, 0xD241, 0x3030, 0x1000, 0x4E75);
        var folder = Directory.CreateTempSubdirectory("genesis-pipeline-");
        var writer = new ProjectWriter(new GenesisPipeline([new PointerLoopDiscovery()]));

        // Act
        var project = writer.Write(rom.Bytes, folder.FullName, null, new Dictionary<string, string>());

        // Assert
        project.DataGroups.Should().Be(1);
        project.Files.Should().Contain("Recompiled/Data/Table1000.cs").And.NotContain("Recompiled/Data/Table2000.cs");
        folder.Delete(true);
    }

    [Test]
    public void pipeline_should_merge_compatible_views_and_preserve_the_program_with_each_pass_disabled()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x207C, 0x00FF, 0x1000, 0x7403, 0x30C2, 0x51CA, 0xFFFC)
            .Words(0x20E, 0x6100, 0x0030, 0x4E75)
            .Words(0x240, 0x207C, 0x00FF, 0x1000, 0x7201, 0xD241, 0x3030, 0x1000, 0x4E75);
        var pipelines = new GenesisPipeline[]
        {
            new([]),
            new([new FixedRamDiscovery()]),
            new([new TableDiscovery()]),
            new([new PointerLoopDiscovery()]),
            new()
        };

        // Act
        var results = pipelines.Select(pipeline => new ProgramComparison(pipeline).Run(rom.Bytes)).ToList();
        var data = new GenesisPipeline().Compile(rom.Bytes).Analysis;

        // Assert
        results.Should().OnlyContain(result => result.Difference == null && result.Registers[0] == 2);
        data.Groups.Should().ContainSingle().Which.Fields.Should().ContainSingle().Which.Accesses.Should().HaveCount(2);
        data.GroupsByRoutine.Keys.Should().BeEquivalentTo(new uint[] { 0x200, 0x240 });
    }

    [Test]
    public void field_grouping_should_find_related_storage_without_processor_operands()
    {
        // Arrange
        var fields = new[]
        {
            new StorageField(0x204, 1, [10, 20], true, false),
            new StorageField(0x200, 2, [10, 20, 30], false, true),
            new StorageField(0x205, 2, [30, 40], true, true)
        };

        // Act
        var groups = new FieldGrouping(maximumGap: 2).Group(fields);

        // Assert
        groups.Should().ContainSingle().Which.Select(field => field.Address).Should().Equal(0x200u, 0x204u);
    }

    [Test]
    public void pipeline_should_run_on_a_non_genesis_program_without_requiring_a_console()
    {
        // Arrange
        var pipeline = new RecompilationPipeline<string, char, string>(
            bytes => System.Text.Encoding.ASCII.GetString(bytes),
            [new Letters(), new Digits()],
            findings => new string(findings.Order().ToArray()));

        // Act
        var result = pipeline.Compile("A1B2"u8.ToArray());

        // Assert
        result.Program.Should().Be("A1B2");
        result.Analysis.Should().Be("12AB");
        typeof(RecompilationPipeline<,,>).Assembly.GetReferencedAssemblies().Should().OnlyContain(reference => reference.Name!.StartsWith("System"));
    }

    [Test]
    public void genesis_pipeline_should_allow_each_pass_to_run_alone_and_emit_stable_source_in_any_order()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Long(0x78, 0x260)
            .Words(0x200, 0x31C0, 0x9010, 0x21C1, 0x9012, 0x207C, 0x00FF, 0x1000, 0x7403)
            .Words(0x210, 0x3218, 0x51CA, 0xFFFC, 0x207C, 0x00FF, 0x2000, 0x7201, 0xD241, 0x3030, 0x1000, 0x4E75)
            .Words(0x260, 0x3038, 0x9010, 0x2238, 0x9012, 0x4E75);
        var program = new RoutineDiscovery().Discover(rom.Bytes);
        var writer = new RoutineSourceWriter();

        // Act
        var baseline = new GenesisPipeline([]).Analyze(program);
        var fixedRam = new GenesisPipeline([new FixedRamDiscovery()]).Analyze(program);
        var indexed = new GenesisPipeline([new TableDiscovery()]).Analyze(program);
        var loops = new GenesisPipeline([new PointerLoopDiscovery()]).Analyze(program);
        var reversed = new GenesisPipeline([new PointerLoopDiscovery(), new TableDiscovery(), new FixedRamDiscovery()]).Analyze(program);
        var complete = new GenesisPipeline().Compile(rom.Bytes);

        // Assert
        baseline.Analysis.Groups.Should().BeEmpty();
        fixedRam.Analysis.Groups.Should().ContainSingle().Which.Address.Should().Be(0xFFFF9010u);
        indexed.Analysis.Groups.Should().ContainSingle().Which.Address.Should().Be(0xFF2000);
        loops.Analysis.Groups.Should().ContainSingle().Which.Address.Should().Be(0xFF1000);
        complete.Analysis.Groups.Should().HaveCount(3);
        writer.Write(reversed, "Game").Should().Be(writer.Write(complete, "Game"));
        writer.Write(baseline, "Game").Should().NotContain("Operations").And.Contain("machine.PostIncrement(");
        new ProgramComparison().Run(rom.Bytes).Difference.Should().BeNull();
    }

    private sealed class Letters : IAnalysisPass<string, char>
    {
        public IEnumerable<char> Discover(string program) => program.Where(char.IsLetter);
    }

    private sealed class Digits : IAnalysisPass<string, char>
    {
        public IEnumerable<char> Discover(string program) => program.Where(char.IsDigit);
    }
}
