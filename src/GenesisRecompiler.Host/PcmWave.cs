using GenesisRecompiler.Runtime.Hardware;

namespace GenesisRecompiler.Host;

public sealed class PcmWave
{
    public const int MaximumBytes = 64 * 1024 * 1024;
    private const uint Riff = 0x46464952;
    private const uint Wave = 0x45564157;
    private const uint Format = 0x20746D66;
    private const uint Data = 0x61746164;

    public SoundClip Read(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);
        if (stream.Length is < 44 or > MaximumBytes || reader.ReadUInt32() != Riff
            || reader.ReadUInt32() != stream.Length - 8 || reader.ReadUInt32() != Wave)
        {
            throw new InvalidDataException("Expected a complete RIFF WAV up to 64 MiB");
        }

        var rate = 0;
        var length = 0;
        var offset = 0L;
        while (stream.Position < stream.Length)
        {
            if (stream.Length - stream.Position < 8)
            {
                throw new InvalidDataException("Incomplete WAV chunk header");
            }

            var kind = reader.ReadUInt32();
            var size = reader.ReadUInt32();
            var next = stream.Position + size + (size & 1);
            if (next > stream.Length)
            {
                throw new InvalidDataException("Incomplete WAV chunk");
            }

            if (kind == Format)
            {
                if (rate != 0 || size < 16 || reader.ReadUInt16() != 1 || reader.ReadUInt16() != 1)
                {
                    throw new InvalidDataException("Expected one mono PCM format");
                }

                rate = reader.ReadInt32();
                if (rate is < 1 or > 384000 || reader.ReadInt32() != rate * 2
                    || reader.ReadUInt16() != 2 || reader.ReadUInt16() != 16)
                {
                    throw new InvalidDataException("Expected 16-bit PCM with a valid sample rate");
                }
            }
            if (kind == Data)
            {
                if (offset != 0 || size == 0 || (size & 1) != 0)
                {
                    throw new InvalidDataException("Expected one nonempty PCM16 data chunk");
                }

                offset = stream.Position;
                length = (int)size / 2;
            }
            stream.Position = next;
        }

        if (rate == 0 || offset == 0)
        {
            throw new InvalidDataException("Missing WAV format or data");
        }

        stream.Position = offset;
        var samples = new short[length];
        for (var index = 0; index < length; index++)
        {
            samples[index] = reader.ReadInt16();
        }
        return new SoundClip(rate, samples);
    }

    public void Write(string path, SoundClip clip)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        using var writer = new BinaryWriter(stream);
        Header(writer, clip.SampleRate, 1, clip.Samples.Length);
        foreach (var sample in clip.Samples)
        {
            writer.Write(sample);
        }
    }

    internal void Header(BinaryWriter writer, int rate, int channels, int samples)
    {
        var bytes = checked(samples * 2);
        writer.Write(Riff);
        writer.Write(36 + bytes);
        writer.Write(Wave);
        writer.Write(Format);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)channels);
        writer.Write(rate);
        writer.Write(rate * channels * 2);
        writer.Write((short)(channels * 2));
        writer.Write((short)16);
        writer.Write(Data);
        writer.Write(bytes);
    }
}
