using System.Security.Cryptography;
using GenesisRecompiler.Runtime.Hardware;

namespace GenesisRecompiler.Host;

public sealed class SoundResourceFiles(string folder, string romSha1)
{
    private readonly string index = Path.Combine(folder, "sounds.txt");
    private readonly string directory = Path.Combine(folder, "sounds");
    private readonly PcmWave codec = new();
    public List<string> Refusals { get; } = [];

    public string Write(SoundResources sounds)
    {
        Directory.CreateDirectory(directory);
        var listed = Entries();
        var added = 0;
        foreach (var recording in sounds.Recordings())
        {
            var name = recording.Name;
            var path = Path.Combine(directory, $"{name}.wav");
            if (File.Exists(path))
            {
                continue;
            }

            codec.Write(path, new SoundClip(recording.SampleRate, recording.Samples));
            var digest = Digest(path);
            if (listed.TryGetValue(name, out var previous) is false || digest != previous)
            {
                File.AppendAllText(index, $"{name} rom={romSha1} sha256={digest} rate={recording.SampleRate} samples={recording.Samples.Length} starts={recording.Starts}\n");
            }
            added++;
        }
        if (sounds.Full)
        {
            Console.Error.WriteLine("Sound recording limit reached. Some sounds were omitted or truncated.");
        }
        return $"sounds in {directory}, {added} new WAV files";
    }

    public SoundResources Load()
    {
        var sounds = new SoundResources();
        var remaining = PcmWave.MaximumBytes;
        foreach (var (name, digest) in Entries())
        {
            var path = Path.Combine(directory, $"{name}.wav");
            if (File.Exists(path) is false)
            {
                continue;
            }

            try
            {
                var length = new FileInfo(path).Length;
                if (length > PcmWave.MaximumBytes)
                {
                    throw new InvalidDataException("WAV exceeds 64 MiB");
                }
                if (Digest(path) == digest)
                {
                    continue;
                }
                if (length > remaining)
                {
                    throw new InvalidDataException("Edited WAV files exceed 64 MiB in total");
                }
                sounds.Replace(name, codec.Read(path));
                remaining -= (int)length;
            }
            catch (Exception failure) when (failure is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                Refusals.Add($"sounds/{name}.wav refused: {failure.Message}");
            }
        }
        return sounds;
    }

    private Dictionary<string, string> Entries()
    {
        var entries = new Dictionary<string, string>();
        if (File.Exists(index))
        {
            foreach (var line in File.ReadLines(index))
            {
                var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length >= 3 && fields[1] == $"rom={romSha1}" && fields[2].StartsWith("sha256=")
                    && fields[0].Length <= 100 && fields[0].All(character => char.IsAsciiLetterOrDigit(character) || character == '-'))
                {
                    entries[fields[0]] = fields[2][7..];
                }
            }
        }
        return entries;
    }

    private string Digest(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
