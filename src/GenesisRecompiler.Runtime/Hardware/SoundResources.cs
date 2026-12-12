namespace GenesisRecompiler.Runtime.Hardware;

public sealed record SoundClip(int SampleRate, short[] Samples);
public sealed record SoundRecording(string Name, int SampleRate, short[] Samples, int Starts);

public sealed class SoundResources
{
    private const int MaximumSamples = 32 * 1024 * 1024 - 22;
    private const int MinimumSamples = 64;
    private const int MaximumSounds = 4096;
    private readonly Dictionary<string, SoundClip> replacements = [];
    private readonly Dictionary<string, Recording> recordings = [];
    private int recordedSamples;

    public int Replacements { get; private set; }
    public bool Full { get; private set; }

    public void Replace(string name, SoundClip clip)
    {
        replacements[name] = clip;
    }

    public IEnumerable<SoundRecording> Recordings()
    {
        foreach (var (name, recording) in recordings)
        {
            if (recording.Audible)
            {
                yield return new SoundRecording(name, recording.Rate, recording.Samples.ToArray(), recording.Starts);
            }
        }
    }

    internal sealed class Recording(int rate)
    {
        public int Rate => rate;
        public List<short> Samples { get; } = [];
        public int Starts { get; set; }
        public bool HasSignal { get; set; }
        public bool Audible => HasSignal && Samples.Count >= MinimumSamples;
    }

    internal sealed class Voice(SoundResources resources, uint masterClock)
    {
        public const int SampleClocks = 1008;
        private readonly int rate = (int)((masterClock + SampleClocks / 2) / SampleClocks);
        private Recording? recording;
        private SoundClip? replacement;
        private long start;
        private int position;

        public bool Replaced => replacement is not null;
        public string? Name { get; private set; }

        public void Start(string? name, long clock)
        {
            Name = name;
            recording = null;
            replacement = null;
            if (name is null)
            {
                return;
            }

            start = clock;
            position = 0;
            if (resources.replacements.TryGetValue(name, out replacement))
            {
                resources.Replacements++;
            }

            if (resources.recordings.TryGetValue(name, out recording) is false)
            {
                if (resources.recordings.Count >= MaximumSounds || resources.recordedSamples >= MaximumSamples)
                {
                    resources.Full = true;
                    return;
                }

                recording = new Recording(rate);
                resources.recordings.Add(name, recording);
            }
            recording.Starts++;
            if (recording.Audible)
            {
                recording = null;
                return;
            }

            resources.recordedSamples -= recording.Samples.Count;
            recording.Samples.Clear();
            recording.HasSignal = false;
        }

        public int Sample(long clock, int original)
        {
            if (Name is null)
            {
                return original;
            }

            if (recording is not null)
            {
                if (resources.recordedSamples >= MaximumSamples)
                {
                    resources.Full = true;
                    recording = null;
                }
                else
                {
                    recording.HasSignal |= original != 0;
                    recording.Samples.Add((short)(Math.Clamp(original, -8192, 8191) * 4));
                    resources.recordedSamples++;
                }
            }

            var index = position++;
            if (replacement is null)
            {
                return original;
            }
            if (replacement.SampleRate != rate)
            {
                var frame = (UInt128)(clock - start) * (uint)replacement.SampleRate / masterClock;
                if (frame >= (uint)replacement.Samples.Length)
                {
                    return 0;
                }
                index = (int)frame;
            }
            if (index >= replacement.Samples.Length)
            {
                return 0;
            }
            return replacement.Samples[index] >> 2;
        }
    }
}
