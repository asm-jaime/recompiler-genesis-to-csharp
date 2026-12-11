using FluentAssertions;
using GenesisRecompiler.Discovery;

namespace GenesisRecompiler.Tests;

public sealed class RoutineDiscoveryTests
{
    [Test]
    public void discovery_should_start_from_the_reset_and_interrupt_vectors()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x00, 0x00FFFE00)
            .Long(0x04, 0x00000200)
            .Long(0x70, 0x023F1388)
            .Long(0x78, 0x00000300)
            .Words(0x200, 0x4E71, 0x60FE)
            .Words(0x300, 0x4E73);

        // Act
        var map = new RoutineDiscovery().Discover(rom.Bytes);

        // Assert
        map.Entries.Should().Equal(0x200u, 0x300u);
        map.Routine(0x200).Source.Should().Be(EntrySource.Reset);
        map.Routine(0x300).Source.Should().Be(EntrySource.Vector);
        map.Routine(0x200).Instructions.Select(instruction => instruction.Address).Should().Equal(0x200u, 0x202u);
    }

    [Test]
    public void discovery_should_follow_branches_and_calls_but_not_fall_into_data_after_a_return()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x6100, 0x001E, 0x6706, 0x4EB9, 0x0000, 0x0240, 0x60FE)
            .Words(0x220, 0x4E75, 0x4AFC, 0xFFFF)
            .Words(0x240, 0x7001, 0x4E75, 0x4E71);

        // Act
        var map = new RoutineDiscovery().Discover(rom.Bytes);

        // Assert
        map.Entries.Should().Equal(0x200u, 0x220u, 0x240u);
        map.Routine(0x200).Instructions.Select(instruction => instruction.Address).Should().Equal(0x200u, 0x204u, 0x206u, 0x20Cu);
        map.Routine(0x220).Instructions.Select(instruction => instruction.Address).Should().Equal(0x220u);
        map.Routine(0x240).Instructions.Select(instruction => instruction.Address).Should().Equal(0x240u, 0x242u);
        map.Routine(0x200).Calls.Should().Equal(0x220u, 0x240u);
        map.Routine(0x220).Source.Should().Be(EntrySource.Call);
    }

    [Test]
    public void discovery_should_follow_a_pc_relative_jump_table()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Long(0x78, 0x00000300)
            .Words(0x200, 0xD040, 0x4EFB, 0x0002, 0x6000, 0x0018, 0x6000, 0x0024, 0x6000, 0x0030, 0xFFFF)
            .Words(0x220, 0x7000, 0x4E75)
            .Words(0x230, 0x7001, 0x4E75)
            .Words(0x240, 0x7002, 0x4E75)
            .Words(0x300, 0xD040, 0x303B, 0x0006, 0x4EFB, 0x0002, 0x0006, 0x000A, 0x000E)
            .Words(0x310, 0x7000, 0x4E75, 0x7001, 0x4E75, 0x7002, 0x4E75);

        // Act
        var map = new RoutineDiscovery().Discover(rom.Bytes);

        // Assert
        map.Entries.Should().Equal(0x200u, 0x300u);
        map.Routine(0x200).Instructions.Select(instruction => instruction.Address).Should()
            .Equal(0x200u, 0x202u, 0x206u, 0x20Au, 0x20Eu, 0x220u, 0x222u, 0x230u, 0x232u, 0x240u, 0x242u);
        map.Routine(0x300).Instructions.Select(instruction => instruction.Address).Should()
            .Equal(0x300u, 0x302u, 0x306u, 0x310u, 0x312u, 0x314u, 0x316u, 0x318u, 0x31Au);
        map.UnresolvedJumps.Should().BeEmpty();
    }

    [Test]
    public void discovery_should_take_every_case_of_a_word_offset_switch_bounded_by_a_compare()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x6000, 0x0010, 0x7000, 0x4E75, 0x7001, 0x4E75, 0x70FF, 0x4E75, 0x4E71)
            .Words(0x212, 0x0C01, 0x0001, 0x6200, 0xFFF4, 0x7000, 0x1001, 0xD080, 0x303B, 0x0006, 0x4EFB, 0x0002)
            .Words(0x228, 0xFFDC, 0xFFE0, 0xFFE8, 0x0000);

        // Act
        var map = new RoutineDiscovery().Discover(rom.Bytes);

        // Assert
        map.Routine(0x200).JumpTargets.Should().Equal(0x204u, 0x208u);
        map.UnresolvedJumps.Should().BeEmpty();
    }

    [Test]
    public void discovery_should_take_every_case_of_a_word_offset_switch_reached_from_two_routines()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x6100, 0x001E, 0x6100, 0x002A, 0x60FE)
            .Words(0x220, 0x7200, 0x6000, 0x001C)
            .Words(0x230, 0x7201, 0x6000, 0x000C)
            .Words(0x240, 0x0C01, 0x0002, 0x6200, 0x0022, 0x7000, 0x1001, 0xD080, 0x303B, 0x0006, 0x4EFB, 0x0002)
            .Words(0x256, 0x0006, 0x000A, 0x000E)
            .Words(0x25C, 0x7000, 0x4E75, 0x7001, 0x4E75, 0x7002, 0x4E75, 0x70FF, 0x4E75);

        // Act
        var map = new RoutineDiscovery().Discover(rom.Bytes);

        // Assert
        map.Routine(0x220).JumpTargets.Should().Equal(0x25Cu, 0x260u, 0x264u);
        map.Routine(0x230).JumpTargets.Should().Equal(0x25Cu, 0x260u, 0x264u);
        map.UnresolvedJumps.Should().BeEmpty();
    }

    [Test]
    public void discovery_should_follow_a_table_of_long_pointers()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0xE548, 0x207B, 0x0006, 0x4E90, 0x4E75)
            .Long(0x20A, 0x00000220)
            .Long(0x20E, 0x00000230)
            .Long(0x212, 0xFFFFFFFF)
            .Words(0x220, 0x7000, 0x4E75)
            .Words(0x230, 0x7001, 0x4E75);

        // Act
        var map = new RoutineDiscovery().Discover(rom.Bytes);

        // Assert
        map.Entries.Should().Equal(0x200u, 0x220u, 0x230u);
        map.Routine(0x200).Calls.Should().Equal(0x220u, 0x230u);
        map.UnresolvedJumps.Should().BeEmpty();
    }

    [Test]
    public void discovery_should_take_pointer_entries_only_when_they_decode_as_code()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x60FE)
            .Long(0x280, 0x00000300)
            .Long(0x284, 0x00000320)
            .Long(0x288, 0x00000340)
            .Words(0x300, 0x7000, 0x4E75)
            .Words(0x320, 0x7000, 0x4AFC);

        // Act
        var map = new RoutineDiscovery().Discover(rom.Bytes);

        // Assert
        map.Entries.Should().Equal(0x200u, 0x300u);
        map.Routine(0x300).Source.Should().Be(EntrySource.Pointer);
    }

    [Test]
    public void discovery_should_not_take_a_pointer_to_a_zero_word_that_would_hide_the_code_after_it()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x60FE)
            .Long(0x280, 0x000002FE)
            .Long(0x284, 0x00000300)
            .Words(0x2FE, 0x0000, 0x4E71, 0x4E75);

        // Act
        var map = new RoutineDiscovery().Discover(rom.Bytes);

        // Assert
        map.Entries.Should().Equal(0x200u, 0x300u);
    }

    [Test]
    public void discovery_should_take_a_pointer_entry_inside_code_found_only_through_another_pointer()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x60FE)
            .Long(0x280, 0x000002FE)
            .Long(0x284, 0x00000300)
            .Words(0x2FE, 0x0080, 0x4E71, 0x4E71, 0x4E75);

        // Act
        var map = new RoutineDiscovery().Discover(rom.Bytes);

        // Assert
        map.Entries.Should().Equal(0x200u, 0x2FEu, 0x300u);
    }

    [Test]
    public void discovery_should_take_a_pointer_entry_at_an_instruction_found_only_through_another_pointer()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x60FE)
            .Long(0x280, 0x000002FC)
            .Long(0x284, 0x00000300)
            .Words(0x2FC, 0x0013, 0x0008, 0x4E71, 0x4E75);

        // Act
        var map = new RoutineDiscovery().Discover(rom.Bytes);

        // Assert
        map.Entries.Should().Equal(0x200u, 0x2FCu, 0x300u);
    }

    [Test]
    public void discovery_should_take_code_after_a_routine_only_when_it_starts_like_a_routine()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x60FE, 0x4E56, 0x0000, 0x4E5E, 0x4E75, 0x4E56, 0x0000, 0x4AFC)
            .Words(0x300, 0x48E7, 0x3F00, 0x4CDF, 0x00FC, 0x4E75);

        // Act
        var map = new RoutineDiscovery().Discover(rom.Bytes);

        // Assert
        map.Entries.Should().Equal(0x200u, 0x202u);
        map.Routine(0x202).Source.Should().Be(EntrySource.AfterRoutine);
    }

    [Test]
    public void discovery_should_take_pushed_code_addresses_as_entries()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x6100, 0x000E, 0x7804, 0x4E75)
            .Words(0x210, 0x487A, 0x0006, 0x4E75, 0x4AFC, 0x7603, 0x4E75);

        // Act
        var map = new RoutineDiscovery().Discover(rom.Bytes);

        // Assert
        map.Entries.Should().Equal(0x200u, 0x210u, 0x218u);
        map.Routine(0x218).Source.Should().Be(EntrySource.Pushed);
    }

    [Test]
    public void discovery_should_take_a_routine_copied_into_ram_as_an_entry()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x207C, 0x00FF, 0xF000, 0x227C, 0x0000, 0x0300, 0x20D9, 0x3091, 0x4EB9, 0x00FF, 0xF000, 0x60FE)
            .Words(0x300, 0x7005, 0x4E75);

        // Act
        var map = new RoutineDiscovery().Discover(rom.Bytes);

        // Assert
        map.Entries.Should().Equal(0x200u, 0x300u);
        map.Routine(0x300).Source.Should().Be(EntrySource.Copied);
        map.RamCopies.Should().Equal(new RamCopy(0xFFF000, 0x300, 4));
    }

    [Test]
    public void discovery_should_list_indirect_jumps_it_cannot_resolve()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x00000200)
            .Words(0x200, 0x2051, 0x4E90, 0x4EB9, 0x00FF, 0x0000, 0x4ED1);

        // Act
        var map = new RoutineDiscovery().Discover(rom.Bytes);

        // Assert
        map.UnresolvedJumps.Should().Equal(
            new UnresolvedJump(0x202, 0x200, UnresolvedReason.IndirectTarget),
            new UnresolvedJump(0x204, 0x200, UnresolvedReason.TargetOutsideRom, 0xFF0000),
            new UnresolvedJump(0x20A, 0x200, UnresolvedReason.IndirectTarget));
    }
}
