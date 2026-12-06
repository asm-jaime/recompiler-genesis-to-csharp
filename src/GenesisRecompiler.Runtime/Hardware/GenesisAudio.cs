namespace GenesisRecompiler.Runtime.Hardware;

public sealed class GenesisAudio
{
    public const int SampleRate = 44100;
    private readonly uint masterClock;
    private const int LowPassRange = 26214;
    private const int FmPreamp = 100;
    private const int PendingSamples = 18;
    private const ulong PowerOnResamplerOffset = 2642544548UL | (430UL << 32);
    private const uint PowerOnAmplitude = 126;
    private readonly Action<short[]> output;
    private readonly GenesisAudioRenderer renderer;
    private GenesisConsole? console;
    private readonly ushort[] selectedRegisters = new ushort[2];
    private long lastClock;

    public GenesisAudio(Action<short[]> output, uint masterClock)
    {
        this.output = output;
        this.masterClock = masterClock;
        renderer = new GenesisAudioRenderer(CreatePowerOnFm(), new PsgSynthesizer(PsgSynthesizer.CreatePowerOnState()), 0,
            CreatePipeline(), Deliver);
    }

    public string? Failure { get; private set; }
    public int MaskedWrites { get; private set; }
    public long Samples { get; private set; }

    public void Attach(GenesisConsole target)
    {
        console = target;
        target.Bus.PortWritten = Write;
    }

    public void Detach()
    {
        if (console is null)
        {
            return;
        }
        console.Bus.PortWritten = null;
        console = null;
    }

    public void FinishFrame(long frameEnd)
    {
        if (Failure is not null)
        {
            return;
        }
        Run(() => renderer.FinishThrough(frameEnd));
    }

    private void Write(GenesisPortWrite write)
    {
        if (Failure is not null || console is null)
        {
            return;
        }
        if (write.Device == "YM")
        {
            var port = (int)(write.Address & 3);
            var value = (byte)write.Value;
            var bank = port >> 1;
            if ((port & 1) == 0)
            {
                selectedRegisters[bank] = value;
                Fm(port, value);
                return;
            }
            Fm(port, Mask(selectedRegisters[bank], value));
            return;
        }
        if (write.Device == "PSG")
        {
            Psg((byte)write.Value);
        }
    }

    private byte Mask(int register, byte value)
    {
        var masked = register switch
        {
            0x22 => value & 0xF7,
            0x27 => value & 0x3F,
            0x2B => value & 0x7F,
            >= 0x90 and <= 0x9F => 0,
            >= 0xB4 and <= 0xB6 => value & 0xF8,
            _ => value
        };
        if (masked != value)
        {
            MaskedWrites++;
        }
        return (byte)masked;
    }

    private void Fm(int port, byte value)
    {
        var clock = Clock();
        Run(() => renderer.WriteFm(clock, port, value));
    }

    private void Psg(byte value)
    {
        var clock = Clock();
        Run(() => renderer.WritePsg(clock, value));
    }

    private long Clock()
    {
        var clock = lastClock;
        if (console is not null)
        {
            var bus = console.Bus;
            clock = bus.Vdp.MasterCycles;
            if (console.SoundProcessorExecuting)
            {
                clock = bus.FrameStart + bus.SoundMasterCycles + bus.SoundAccessCycles * 15L;
            }
        }
        clock = Math.Max(clock, Math.Max(lastClock, renderer.FrameStart));
        lastClock = clock;
        return clock;
    }

    private void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception) when (exception is NotSupportedException or OverflowException or ArgumentException or InvalidOperationException)
        {
            Failure = exception.Message;
        }
    }

    private void Deliver(long clock, short[] samples)
    {
        Samples += samples.Length / 2;
        output(samples);
    }

    private FmChannelsSynthesizer CreatePowerOnFm()
    {
        var voices = Enumerable.Range(0, 6).Select(channel => new FmVoiceState(channel, 0, 10, 0, 0, 0, 0, 0, 0, 0, 8, PowerOnAmplitude, 0, 0,
            Enumerable.Range(0, 4).Select(_ => PowerOnOperator()).ToArray())).ToArray();
        var pans = Enumerable.Repeat(true, 6).ToArray();
        return new FmChannelsSynthesizer(voices, pans, pans, 0, 0, 0);
    }

    private FmOperatorVoiceState PowerOnOperator()
    {
        var parameters = new FmEnvelopeParameters(0, 0, 0, new FmEnvelopeRates(11, 144, 11, 144, 11, 144, 11, 16));
        return new FmOperatorVoiceState(0, uint.MaxValue, new FmEnvelopeState(FmEnvelopePhase.Off, 1023, 1023), parameters,
            false, 3, 0, 0, 0, 0, 34, 1, 0, 0);
    }

    private AudioPipelineState CreatePipeline()
    {
        return new AudioPipelineState(masterClock, SampleRate, PowerOnResamplerOffset, 0, 0, new int[PendingSamples], new int[PendingSamples],
            0, 0, 0, 0, LowPassRange, FmPreamp);
    }
}
