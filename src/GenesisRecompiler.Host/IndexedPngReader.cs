using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace GenesisRecompiler.Host;

public sealed record IndexedPng(int Width, int Height, int BitDepth, int ColourType, int[] Palette, byte[] Transparency, byte[] Indices);

public sealed class IndexedPngReader
{
    private const int IndexedColour = 3;
    private const int SignatureLength = 8;
    private const int ChunkOverhead = 12;
    private readonly byte[] signature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    public IndexedPng Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length < SignatureLength || bytes.AsSpan(0, SignatureLength).SequenceEqual(signature) is false)
        {
            throw new InvalidDataException("not a PNG file");
        }

        var position = SignatureLength;
        var width = 0;
        var height = 0;
        var bitDepth = 0;
        var colourType = 0;
        var interlace = 0;
        int[] palette = [];
        byte[] transparency = [];
        using var compressed = new MemoryStream();
        while (position + ChunkOverhead <= bytes.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(position));
            var type = Encoding.ASCII.GetString(bytes, position + 4, 4);
            if (length < 0 || position + ChunkOverhead + length > bytes.Length)
            {
                throw new InvalidDataException($"chunk {type} is cut short");
            }

            var data = bytes.AsSpan(position + 8, length).ToArray();
            switch (type)
            {
                case "IHDR" when length < 13:
                    throw new InvalidDataException("its header is cut short");
                case "IHDR":
                    width = BinaryPrimitives.ReadInt32BigEndian(data);
                    height = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(4));
                    bitDepth = data[8];
                    colourType = data[9];
                    interlace = data[12];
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

            position += ChunkOverhead + length;
        }

        if (colourType != IndexedColour)
        {
            throw new InvalidDataException($"not indexed (PNG colour type {colourType}, {ColourTypeName(colourType)})");
        }

        if (bitDepth is not (4 or 8))
        {
            throw new InvalidDataException($"indexed with {bitDepth} bits per pixel, not 4 or 8");
        }

        if (interlace != 0)
        {
            throw new InvalidDataException("interlaced");
        }

        compressed.Position = 0;
        using var zlib = new ZLibStream(compressed, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        zlib.CopyTo(raw);
        var rowLength = (width * bitDepth + 7) / 8;
        var rows = raw.ToArray();
        if (rows.Length < (rowLength + 1) * height)
        {
            throw new InvalidDataException("image data is cut short");
        }

        var previous = new byte[rowLength];
        var current = new byte[rowLength];
        var indices = new byte[width * height];
        for (var line = 0; line < height; line++)
        {
            var start = line * (rowLength + 1);
            Unfilter(rows[start], rows.AsSpan(start + 1, rowLength), previous, current, (bitDepth + 7) / 8);
            for (var column = 0; column < width; column++)
            {
                indices[line * width + column] = bitDepth switch
                {
                    8 => current[column],
                    _ => (byte)((current[column / 2] >> ((column & 1) switch { 0 => 4, _ => 0 })) & 15)
                };
            }

            (previous, current) = (current, previous);
        }

        return new IndexedPng(width, height, bitDepth, colourType, palette, transparency, indices);
    }

    private void Unfilter(byte filter, ReadOnlySpan<byte> filtered, byte[] previous, byte[] current, int bytesPerPixel)
    {
        for (var index = 0; index < filtered.Length; index++)
        {
            var left = 0;
            var upLeft = 0;
            if (index >= bytesPerPixel)
            {
                left = current[index - bytesPerPixel];
                upLeft = previous[index - bytesPerPixel];
            }

            var up = previous[index];
            var predicted = filter switch
            {
                0 => 0,
                1 => left,
                2 => up,
                3 => (left + up) / 2,
                4 => Paeth(left, up, upLeft),
                _ => throw new InvalidDataException($"unknown row filter {filter}")
            };
            current[index] = (byte)(filtered[index] + predicted);
        }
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

    private string ColourTypeName(int colourType)
    {
        return colourType switch
        {
            0 => "grey",
            2 => "RGB",
            4 => "grey with alpha",
            6 => "RGBA",
            _ => "unknown"
        };
    }
}
