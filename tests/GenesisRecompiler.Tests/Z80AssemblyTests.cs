using FluentAssertions;
using GenesisRecompiler.Host;

namespace GenesisRecompiler.Tests;

public sealed class Z80AssemblyTests
{
    [Test]
    public void z80_decoder_should_preserve_every_opcode_family_including_aliases_and_ignored_prefixes()
    {
        // Arrange
        var decoder = new Z80Decoder();
        byte[][] prefixes = [[], [0xCB], [0xED], [0xDD], [0xFD], [0xDD, 0xCB, 0x80], [0xFD, 0xCB, 0x7F], [0xFD, 0xDD]];

        // Act
        var results = new List<(string Text, string Original, string Assembled)>();
        foreach (var prefix in prefixes)
        {
            for (var opcode = 0; opcode < 256; opcode++)
            {
                byte[] source = [.. prefix, (byte)opcode, 0xFE, 0x34, 0x12, 0x00];
                var instruction = decoder.Decode(source, 0x1000)!;
                results.Add((instruction.Text, Convert.ToHexString(source[..instruction.Length]),
                    Convert.ToHexString(decoder.Assemble(instruction.Text, 0x1000))));
            }
        }

        // Assert
        results.Where(result => result.Original != result.Assembled).Should().BeEmpty();
        decoder.Decode([0xDD, 0x66, 0xFD], 0)!.Text.Should().Be("ld h,(ix-$03)");
        decoder.Decode([0xFD, 0xCB, 0x05, 0xAE], 0)!.Text.Should().Be("res 5,(iy+$05)");
        decoder.Decode([0x18, 0xFC], 0)!.Text.Should().Be("jr $FFFE");
        decoder.Decode([0xED, 0x43, 0x35], 0).Should().BeNull();
        decoder.Assemble("LD (IX+$02), $AF", 0).Should().Equal(0xDD, 0x36, 0x02, 0xAF);
        decoder.Assemble("call nz,$1234", 0).Should().Equal(0xC4, 0x34, 0x12);
        decoder.Invoking(target => target.Assemble("jr $0100", 0)).Should().Throw<InvalidDataException>();
    }
}
