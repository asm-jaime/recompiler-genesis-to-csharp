using System.Buffers.Binary;
using System.IO.Compression;
using FluentAssertions;
using GenesisRecompiler.Host;

namespace GenesisRecompiler.Tests;

public sealed class IndexedPngTests
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), $"indexed-png-{Guid.NewGuid():N}");

    [TearDown]
    public void RemoveFolder()
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, true);
        }
    }

    [Test]
    public void indexed_png_reader_should_read_back_the_indices_and_palette_the_writer_wrote()
    {
        // Arrange
        var width = 13;
        var height = 5;
        var indices = Enumerable.Range(0, width * height).Select(index => (byte)((index * 7) & 15)).ToArray();
        var palette = Enumerable.Range(0, 16).Select(index => index * 0x0F0E0D).ToArray();
        var fourBit = Path.Combine(folder, "four.png");
        var eightBit = Path.Combine(folder, "eight.png");
        new IndexedPngWriter().Write(fourBit, width, height, indices, palette);
        new IndexedPngWriter().Write(eightBit, width, height, indices, palette, 8);

        // Act
        var four = new IndexedPngReader().Read(fourBit);
        var eight = new IndexedPngReader().Read(eightBit);

        // Assert
        (four.Width, four.Height, four.BitDepth, four.ColourType).Should().Be((width, height, 4, 3));
        (eight.Width, eight.Height, eight.BitDepth, eight.ColourType).Should().Be((width, height, 8, 3));
        four.Indices.Should().Equal(indices);
        eight.Indices.Should().Equal(indices);
        four.Palette.Should().Equal(palette);
        eight.Palette.Should().Equal(palette);
        four.Transparency.Should().Equal(0);
    }

    [Test]
    public void indexed_png_reader_should_undo_the_row_filters_an_editor_writes()
    {
        // Arrange
        var width = 9;
        var height = 5;
        var indices = Enumerable.Range(0, width * height).Select(index => (byte)((index * 5 + index / width) % 16)).ToArray();
        var path = Path.Combine(folder, "filtered.png");
        WriteFilteredEightBit(path, width, height, indices);

        // Act
        var png = new IndexedPngReader().Read(path);

        // Assert
        png.Indices.Should().Equal(indices);
    }

    private void WriteFilteredEightBit(string path, int width, int height, byte[] indices)
    {
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, true))
        {
            for (var line = 0; line < height; line++)
            {
                var filter = line % 5;
                zlib.WriteByte((byte)filter);
                for (var column = 0; column < width; column++)
                {
                    var current = indices[line * width + column];
                    var left = 0;
                    var up = 0;
                    var upLeft = 0;
                    if (column > 0)
                    {
                        left = indices[line * width + column - 1];
                    }
                    if (line > 0)
                    {
                        up = indices[(line - 1) * width + column];
                    }
                    if (column > 0 && line > 0)
                    {
                        upLeft = indices[(line - 1) * width + column - 1];
                    }
                    var predicted = filter switch
                    {
                        1 => left,
                        2 => up,
                        3 => (left + up) / 2,
                        4 => Paeth(left, up, upLeft),
                        _ => 0
                    };
                    zlib.WriteByte((byte)(current - predicted));
                }
            }
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = 3;
        Directory.CreateDirectory(folder);
        using var file = File.Create(path);
        file.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        WriteChunk(file, "IHDR", header);
        WriteChunk(file, "PLTE", new byte[16 * 3]);
        WriteChunk(file, "IDAT", compressed.ToArray());
        WriteChunk(file, "IEND", []);
    }

    private int Paeth(int left, int up, int upLeft)
    {
        var estimate = left + up - upLeft;
        var toLeft = Math.Abs(estimate - left);
        var toUp = Math.Abs(estimate - up);
        var toUpLeft = Math.Abs(estimate - upLeft);
        if (toLeft <= toUp && toLeft <= toUpLeft)
        {
            return left;
        }
        if (toUp <= toUpLeft)
        {
            return up;
        }
        return upLeft;
    }

    private void WriteChunk(Stream file, string type, byte[] data)
    {
        var length = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        file.Write(length);
        var typeBytes = type.Select(character => (byte)character).ToArray();
        file.Write(typeBytes);
        file.Write(data);
        var crc = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, new PngChecksum().Compute(typeBytes, data));
        file.Write(crc);
    }
}
