using FluentAssertions;
using GenesisRecompiler.Decoding;
using GenesisRecompiler.Discovery;

namespace GenesisRecompiler.Tests;

public sealed class DataDiscoveryTests
{
    [Test]
    public void inline_tables_should_exclude_rom_lookups_that_start_inside_an_instruction()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x303C, 0x0001, 0xD040, 0x323B, 0x00FA, 0x4E75);

        // Act
        var data = new DataDiscovery().Discover(new RoutineDiscovery().Discover(rom.Bytes));

        // Assert
        data.Groups.Should().BeEmpty();
    }

    [Test]
    public void inline_tables_should_drop_uncertain_bases_scales_and_conflicting_strides()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x207C, 0x00FF, 0x4000, 0xE748, 0x3230, 0x0800, 0x7001, 0x3230, 0x0000)
            .Words(0x212, 0xE788, 0x6602, 0x4E71, 0x3230, 0x0000, 0x207C, 0x00C0, 0x0000, 0xE788, 0x3230, 0x0000)
            .Words(0x228, 0x207C, 0x00FF, 0x5000, 0xE788, 0x3230, 0x0000, 0x7402, 0xE58A, 0x3230, 0x2000, 0x4E75);

        // Act
        var data = new DataDiscovery().Discover(new RoutineDiscovery().Discover(rom.Bytes));

        // Assert
        data.Groups.Should().BeEmpty();
    }

    [Test]
    public void table_discovery_should_forget_a_returned_pointer_when_an_absolute_jump_can_bypass_the_call()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x6606, 0x4EF9, 0x0000, 0x020E, 0x6100, 0x0036, 0x2040, 0x3228, 0x0004, 0x4E75)
            .Words(0x240, 0xC0FC, 0x0014, 0x0680, 0x00FF, 0x4000, 0x4E75);

        // Act
        var data = new DataDiscovery().Discover(new RoutineDiscovery().Discover(rom.Bytes));

        // Assert
        data.Groups.Should().BeEmpty();
    }

    [Test]
    public void data_discovery_should_link_readers_and_writers_of_neighbouring_ram_fields()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x33C0, 0x00FF, 0x1000, 0x13C1, 0x00FF, 0x1002, 0x6100, 0x0032, 0x4E75)
            .Words(0x240, 0x3039, 0x00FF, 0x1000, 0x1239, 0x00FF, 0x1002, 0x4E75);

        // Act
        var data = new DataDiscovery().Discover(new RoutineDiscovery().Discover(rom.Bytes));

        // Assert
        var group = data.Groups.Should().ContainSingle().Which;
        group.Address.Should().Be(0xFF1000);
        group.Fields.Select(field => (field.Offset, field.Size)).Should().Equal((0, OperandSize.Word), (2, OperandSize.Byte));
        group.Accesses.Where(access => access.Read).Select(access => access.Entry).Should().Equal(0x240u, 0x240u);
        group.Accesses.Where(access => access.Written).Select(access => access.Entry).Should().Equal(0x200u, 0x200u);
    }

    [Test]
    public void data_discovery_should_exclude_aliases_devices_and_shared_instruction_sites()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Long(0x78, 0x240)
            .Words(0x200, 0x33C0, 0x00FF, 0x1000, 0x33C1, 0x00FF, 0x1002, 0x13C0, 0x00E0, 0x1001)
            .Words(0x212, 0x33C0, 0x00C0, 0x0000, 0x33C1, 0x00C0, 0x0002, 0x6000, 0x0060)
            .Words(0x240, 0x3039, 0x00FF, 0x1000, 0x3239, 0x00FF, 0x1002)
            .Words(0x24C, 0x3039, 0x00C0, 0x0000, 0x3239, 0x00C0, 0x0002, 0x6000, 0x0026)
            .Words(0x280, 0x5279, 0x00FF, 0x2000, 0x5279, 0x00FF, 0x2002, 0x4E75);

        // Act
        var data = new DataDiscovery().Discover(new RoutineDiscovery().Discover(rom.Bytes));

        // Assert
        data.Groups.Should().BeEmpty();
    }
}
