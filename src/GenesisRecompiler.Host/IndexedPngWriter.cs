using System.Buffers.Binary;
using System.IO.Compression;

namespace GenesisRecompiler.Host;

public sealed class IndexedPngWriter
{
    private const byte NoFilter = 0;
    private const int DefaultBitDepth = 4;
    private const byte IndexedColour = 3;
    private const byte Transparent = 0;

    public void Write(string path, int width, int height, byte[] indices, int[] paletteRgb, int bitDepth = DefaultBitDepth)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var file = File.Create(path);
        file.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = (byte)bitDepth;
        header[9] = IndexedColour;
        WriteChunk(file, "IHDR", header);
        WriteChunk(file, "PLTE", Palette(paletteRgb));
        WriteChunk(file, "tRNS", [Transparent]);
        WriteChunk(file, "IDAT", Compressed(width, height, indices, bitDepth));
        WriteChunk(file, "IEND", []);
    }

    private byte[] Palette(int[] paletteRgb)
    {
        var palette = new byte[paletteRgb.Length * 3];
        for (var index = 0; index < paletteRgb.Length; index++)
        {
            palette[index * 3] = (byte)(paletteRgb[index] >> 16);
            palette[index * 3 + 1] = (byte)(paletteRgb[index] >> 8);
            palette[index * 3 + 2] = (byte)paletteRgb[index];
        }

        return palette;
    }

    private byte[] Compressed(int width, int height, byte[] indices, int bitDepth)
    {
        var rowLength = (width * bitDepth + 7) / 8;
        var row = new byte[rowLength];
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, true))
        {
            for (var line = 0; line < height; line++)
            {
                Array.Clear(row);
                for (var column = 0; column < width; column++)
                {
                    if (bitDepth == 8)
                    {
                        row[column] = indices[line * width + column];
                        continue;
                    }

                    var shift = (column & 1) switch { 0 => 4, _ => 0 };
                    row[column / 2] |= (byte)((indices[line * width + column] & 15) << shift);
                }

                zlib.WriteByte(NoFilter);
                zlib.Write(row);
            }
        }

        return output.ToArray();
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
