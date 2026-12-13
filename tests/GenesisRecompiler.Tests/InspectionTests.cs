using System.Text.Json;
using FluentAssertions;
using GenesisRecompiler.Cli;

namespace GenesisRecompiler.Tests;

public sealed class InspectionTests
{
    [Test]
    public void analysis_should_report_generated_views_and_field_addresses()
    {
        // Arrange
        var inspection = new Inspection(ProgramBytes());

        // Act
        var report = JsonDocument.Parse(inspection.Analyze()).RootElement;

        // Assert
        report.GetProperty("routines").GetInt32().Should().Be(2);
        var group = report.GetProperty("groups").EnumerateArray().Single();
        group.GetProperty("view").GetString().Should().Be("Ram1000");
        group.GetProperty("fields")[1].GetProperty("address").GetString().Should().Be("FF1002");
    }

    [Test]
    public void field_lookup_should_match_data_map_readers_and_writers_at_their_instruction_sites()
    {
        // Arrange
        var rom = ProgramBytes();
        var data = new GenesisPipeline().Compile(rom).Analysis;
        var field = data.Groups.Single().Fields.Single(member => member.Offset == 2);
        var inspection = new Inspection(rom);

        // Act
        var readers = Sites(inspection.Readers(0xFF1002));
        var writers = Sites(inspection.Writers(0xFF1002));

        // Assert
        readers.Should().Equal(field.Accesses.Where(access => access.Read).Select(access => (access.Entry, access.Site)));
        writers.Should().Equal(field.Accesses.Where(access => access.Written).Select(access => (access.Entry, access.Site)));
        readers.Should().Equal((0x240u, 0x246u));
        writers.Should().Equal((0x200u, 0x206u));
        Sites(inspection.Readers(0xFF2000)).Should().BeEmpty();
    }

    [Test]
    public void routine_lookup_should_identify_the_generated_method_and_decoded_operation()
    {
        // Arrange
        var inspection = new Inspection(ProgramBytes());

        // Act
        var routine = JsonDocument.Parse(inspection.Routine(0x240)).RootElement;

        // Assert
        routine.GetProperty("method").GetString().Should().Be("Ram1000Operations.Routine000240");
        routine.GetProperty("instructions")[0].GetProperty("operation").GetString().Should().Be("Move");
        inspection.Invoking(query => query.Routine(0x244)).Should().Throw<ArgumentException>();
    }

    private (uint Entry, uint Site)[] Sites(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.EnumerateArray().Select(item => (
            Convert.ToUInt32(item.GetProperty("entry").GetString(), 16),
            Convert.ToUInt32(item.GetProperty("site").GetString(), 16))).ToArray();
    }

    private byte[] ProgramBytes()
    {
        return new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x33C0, 0x00FF, 0x1000, 0x13C1, 0x00FF, 0x1002, 0x6100, 0x0032, 0x4E75)
            .Words(0x240, 0x3039, 0x00FF, 0x1000, 0x1239, 0x00FF, 0x1002, 0x4E75).Bytes;
    }
}
