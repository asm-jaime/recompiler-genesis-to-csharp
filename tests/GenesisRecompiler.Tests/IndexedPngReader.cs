using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace GenesisRecompiler.Tests;

public sealed record IndexedPng(int Width, int Height, int BitDepth, int ColourType, int[] Palette, byte[] Transparency, byte[] Indices);

public sealed class IndexedPngReader
{
    public IndexedPng Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var position = 8;
        var width = 0;
        var height = 0;
        var bitDepth = 0;
        var colourType = 0;
        int[] palette = [];
        byte[] transparency = [];
        using var compressed = new MemoryStream();
        while (position < bytes.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(position));
            var type = Encoding.ASCII.GetString(bytes, position + 4, 4);
            var data = bytes.AsSpan(position + 8, length).ToArray();
            switch (type)
            {
                case "IHDR":
                    width = BinaryPrimitives.ReadInt32BigEndian(data);
                    height = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(4));
                    bitDepth = data[8];
                    colourType = data[9];
                    break;
                case "PLTE":
                    palette = Enumerable.Range(0, length / 3).Select(index => (data[index * 3] << 16) | (data[index * 3 + 1] << 8) | data[index * 3 + 2]).ToArray();
                    break;
                case "tRNS":
                    transparency = data;
                    break;
                case "IDAT":
                    compressed.Write(data);
                    break;
            }

            position += 12 + length;
        }

        compressed.Position = 0;
        using var zlib = new ZLibStream(compressed, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        zlib.CopyTo(raw);
        var rows = raw.ToArray();
        var rowLength = (width + 1) / 2;
        var indices = new byte[width * height];
        for (var line = 0; line < height; line++)
        {
            var row = line * (rowLength + 1);
            if (rows[row] != 0)
            {
                throw new NotSupportedException("only filter 0 rows are read");
            }

            for (var column = 0; column < width; column++)
            {
                var pair = rows[row + 1 + column / 2];
                var shift = (column & 1) switch { 0 => 4, _ => 0 };
                indices[line * width + column] = (byte)((pair >> shift) & 15);
            }
        }

        return new IndexedPng(width, height, bitDepth, colourType, palette, transparency, indices);
    }
}
