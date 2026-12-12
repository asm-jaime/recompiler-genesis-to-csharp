namespace GenesisRecompiler.Runtime.Hardware;

public readonly record struct FmChannelsSample(int Channel0, int Channel1, int Channel2,
    int Channel3, int Channel4, int Channel5, int Left, int Right)
{
    public int ChannelOutput(int channel) => channel switch
    {
        0 => Channel0,
        1 => Channel1,
        2 => Channel2,
        3 => Channel3,
        4 => Channel4,
        5 => Channel5,
        _ => throw new ArgumentOutOfRangeException(nameof(channel))
    };
}

public sealed record FmChannelsCheckpoint(IReadOnlyList<FmVoiceCheckpoint> Voices,
    IReadOnlyList<bool> PanLeft, IReadOnlyList<bool> PanRight, FmTimerCheckpoint? Timers);

public sealed class FmChannelsSynthesizer
{
    private readonly FmVoiceSynthesizer[] voices;
    private readonly bool[] panLeft;
    private readonly bool[] panRight;
    private readonly int[] samples = new int[6];
    private readonly Action<long, int>[] channelOutputs;
    private ushort address;
    private readonly FmTimers? timers;
    internal FmResources? Resources { get; set; }
    public bool DacEnabled { get; private set; }
    public int DacOutput { get; private set; }

    public FmChannelsSynthesizer(IReadOnlyList<FmVoiceState> initial,
        IReadOnlyList<bool> initialPanLeft, IReadOnlyList<bool> initialPanRight,
        long nextSampleClock, ushort initialAddress, byte initialFrequencyLatch, FmTimers? timerClock = null)
    {
        if (initial.Count != 6 || initialPanLeft.Count != 6 || initialPanRight.Count != 6)
        {
            throw new ArgumentException("Six FM voices and stereo pan states are required.");
        }
        for (var channel = 0; channel < 6; channel++)
        {
            if (initial[channel].Channel != channel)
            {
                throw new ArgumentException("FM voices must be in channel order.", nameof(initial));
            }
        }
        voices = initial.Select(value => new FmVoiceSynthesizer(value, nextSampleClock,
            initialAddress, initialFrequencyLatch)).ToArray();
        channelOutputs = CreateChannelOutputs();
        panLeft = initialPanLeft.ToArray();
        panRight = initialPanRight.ToArray();
        NextSampleClock = nextSampleClock;
        address = initialAddress;
        timers = timerClock;
    }

    public long NextSampleClock { get; private set; }
    public IEnumerable<FmVoiceState> Voices => voices.Select(voice => voice.State);

    public FmChannelsSynthesizer(FmChannelsCheckpoint checkpoint)
    {
        if (checkpoint.Voices.Count != 6 || checkpoint.PanLeft.Count != 6 || checkpoint.PanRight.Count != 6)
        {
            throw new ArgumentException("Six FM voice and pan checkpoints are required.", nameof(checkpoint));
        }
        voices = checkpoint.Voices.Select(value => new FmVoiceSynthesizer(value)).ToArray();
        channelOutputs = CreateChannelOutputs();
        panLeft = checkpoint.PanLeft.ToArray();
        panRight = checkpoint.PanRight.ToArray();
        NextSampleClock = checkpoint.Voices[0].NextSampleClock;
        address = checkpoint.Voices[0].Address;
        timers = checkpoint.Timers switch
        {
            { } timer => new FmTimers(timer),
            _ => null
        };
    }

    public FmChannelsCheckpoint CaptureState() => new(voices.Select(voice => voice.CaptureState()).ToArray(),
        panLeft.ToArray(), panRight.ToArray(), timers?.CaptureState());

    private Action<long, int>[] CreateChannelOutputs()
    {
        return Enumerable.Range(0, samples.Length)
            .Select(channel => new Action<long, int>((_, value) => samples[channel] = value))
            .ToArray();
    }

    public void AdvanceTo(long masterClock, Action<long, FmChannelsSample> output)
    {
        while (NextSampleClock < masterClock)
        {
            var left = 0;
            var right = 0;
            for (var channel = 0; channel < 6; channel++)
            {
                voices[channel].AdvanceTo(NextSampleClock + 1, channelOutputs[channel]);
                if (channel == 5 && DacEnabled)
                {
                    samples[channel] = DacOutput;
                }
                if (Resources is not null)
                {
                    samples[channel] = Resources.Sample(channel, NextSampleClock, samples[channel], DacEnabled);
                }
                var sample = Math.Clamp(samples[channel], -8192, 8191);
                left += panLeft[channel] switch
                {
                    true => sample,
                    _ => 0
                };
                right += panRight[channel] switch
                {
                    true => sample,
                    _ => 0
                };
                left += sample switch
                {
                    < 0 => -(panLeft[channel] switch
                    {
                        true => 96,
                        _ => 128
                    }),
                    _ => 128
                };
                right += sample switch
                {
                    < 0 => -(panRight[channel] switch
                    {
                        true => 96,
                        _ => 128
                    }),
                    _ => 128
                };
            }
            output(NextSampleClock, new FmChannelsSample(samples[0], samples[1], samples[2],
                samples[3], samples[4], samples[5], left, right));
            NextSampleClock += 1008;
        }
        timers?.AdvanceTo(masterClock);
    }

    public byte ReadStatus(long masterClock, int port, Action<long, FmChannelsSample> output)
    {
        if (timers is null)
        {
            throw new InvalidOperationException("FM status requires an initial timer clock.");
        }
        if (port == 0)
        {
            AdvanceTo(masterClock, output);
        }
        return timers.ReadStatus(masterClock, port);
    }

    public void Write(long masterClock, int port, byte value, Action<long, FmChannelsSample> output)
    {
        if (port is < 0 or > 3)
        {
            throw new ArgumentOutOfRangeException(nameof(port));
        }
        if ((port & 1) == 0)
        {
            address = (ushort)(value | (port switch
            {
                2 => 256,
                _ => 0
            }));
            return;
        }
        SetRegister(masterClock, address, value, output);
    }

    public void SetRegister(long masterClock, ushort register, byte value, Action<long, FmChannelsSample> output)
    {
        AdvanceTo(masterClock, output);
        address = register;
        if (address == 0x2a)
        {
            DacOutput = (value - 0x80) << 6;
        }
        if (address == 0x2b)
        {
            DacEnabled = (value & 128) != 0;
        }
        if ((address & 0x1fc) is 0xb4 or 0x1b4)
        {
            var channel = (address & 3) + (address switch
            {
                >= 256 => 3,
                _ => 0
            });
            if ((address & 3) != 3)
            {
                panLeft[channel] = (value & 128) != 0;
                panRight[channel] = (value & 64) != 0;
            }
        }
        foreach (var voice in voices)
        {
            voice.SetRegister(register, value);
        }
        Resources?.SetRegister(masterClock, register, value, DacEnabled, voices);
        timers?.SetRegister(masterClock, register, value);
    }
}
