using System.Buffers.Binary;
using System.IO.Compression;

namespace GenesisRecompiler.Host;

public sealed class PngWriter
{
    private const int BytesPerPixel = 3;
    private const byte NoFilter = 0;
    private const byte BitDepth = 8;
    private const byte TrueColour = 2;

    public void Write(GenesisFrame frame, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var file = File.Create(path);
        file.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, frame.Width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), frame.Height);
        header[8] = BitDepth;
        header[9] = TrueColour;
        WriteChunk(file, "IHDR", header);
        WriteChunk(file, "IDAT", Compressed(frame));
        WriteChunk(file, "IEND", []);
    }

    private byte[] Compressed(GenesisFrame frame)
    {
        var rowLength = frame.Width * BytesPerPixel;
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Fastest, true))
        {
            for (var row = 0; row < frame.Height; row++)
            {
                zlib.WriteByte(NoFilter);
                zlib.Write(frame.Rgb, row * rowLength, rowLength);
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
