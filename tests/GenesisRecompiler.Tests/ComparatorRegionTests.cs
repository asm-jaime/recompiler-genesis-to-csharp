using FluentAssertions;
using GenesisRecompiler.Comparator.Emulator;
using GenesisRecompiler.Reference;

namespace GenesisRecompiler.Tests;

public sealed class ComparatorRegionTests
{
    [Test]
    public void comparator_should_use_the_cartridge_region_for_the_version_register_and_frame_length()
    {
        // Arrange
        var europe = ConsoleFor('E');
        var americas = ConsoleFor('U');
        var japan = ConsoleFor('J');

        // Act
        foreach (var console in new[] { europe, americas, japan })
        {
            console.RunFrame();
            console.RunFrame();
        }

        // Assert
        europe.Bus.ReadByte(0xA10001, M68000AccessKind.Read, true).Should().Be(0xE0);
        americas.Bus.ReadByte(0xA10001, M68000AccessKind.Read, true).Should().Be(0xA0);
        japan.Bus.ReadByte(0xA10001, M68000AccessKind.Read, true).Should().Be(0x20);
        europe.Bus.FrameStart.Should().Be(313 * 3420);
        americas.Bus.FrameStart.Should().Be(262 * 3420);
        japan.Bus.FrameStart.Should().Be(262 * 3420);
    }

    private GenesisConsole ConsoleFor(char region)
    {
        var rom = new HandAssembledRom(0x400)
            .Long(0x00, 0xFFFE00)
            .Long(0x04, 0x200)
            .Words(0x1F0, (ushort)(region << 8))
            .Words(0x200, 0x60FE);
        return new GenesisConsole(rom.Bytes);
    }
}
