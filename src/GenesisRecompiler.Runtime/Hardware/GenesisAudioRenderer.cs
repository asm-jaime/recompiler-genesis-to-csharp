namespace GenesisRecompiler.Runtime.Hardware;

public sealed record AudioPipelineState(uint MasterClock, int SampleRate, ulong ResamplerOffset,
    int LeftIntegrator, int RightIntegrator, IReadOnlyList<int> LeftPending, IReadOnlyList<int> RightPending,
    int LastFmLeft, int LastFmRight, short FilterLeft, short FilterRight, int LowPassRange, int FmPreamp);

public sealed record GenesisAudioCheckpoint(FmChannelsCheckpoint Fm, PsgState Psg,
    long FrameStart, AudioPipelineState Pipeline);

public sealed class GenesisAudioRenderer
{
    public SoundScene Scene { get; }
    private readonly PsgResources? tones;
    private readonly BandLimitedStereoResampler resampler;
    private readonly AudioPipelineState configuration;
    private readonly Action<long, short[]> output;
    private int lastFmLeft;
    private int lastFmRight;
    private int filterLeft;
    private int filterRight;

    public GenesisAudioRenderer(FmChannelsSynthesizer fm, PsgSynthesizer psg,
        long frameStart, AudioPipelineState initial, Action<long, short[]> output, SoundResources? resources = null)
    {
        Scene = new SoundScene(fm, psg);
        if (resources is not null)
        {
            fm.Resources = new FmResources(resources, initial.MasterClock);
            tones = new PsgResources(resources, initial.MasterClock, AddPsgDelta);
        }
        this.output = output;
        FrameStart = frameStart;
        configuration = initial;
        resampler = new BandLimitedStereoResampler(initial.MasterClock, initial.SampleRate,
            initial.ResamplerOffset, initial.LeftIntegrator, initial.RightIntegrator,
            initial.LeftPending, initial.RightPending);
        lastFmLeft = initial.LastFmLeft;
        lastFmRight = initial.LastFmRight;
        filterLeft = initial.FilterLeft;
        filterRight = initial.FilterRight;
    }

    public long FrameStart { get; private set; }
    public ulong ResamplerFactor => resampler.Factor;

    public GenesisAudioRenderer(GenesisAudioCheckpoint checkpoint, Action<long, short[]> output)
        : this(new FmChannelsSynthesizer(checkpoint.Fm), new PsgSynthesizer(checkpoint.Psg),
            checkpoint.FrameStart, checkpoint.Pipeline, output)
    {
    }

    public GenesisAudioCheckpoint CaptureState()
    {
        var state = resampler.CaptureState();
        return new GenesisAudioCheckpoint(Scene.Fm.CaptureState(), Scene.Psg.State, FrameStart, configuration with
        {
            ResamplerOffset = state.Offset, LeftIntegrator = state.LeftIntegrator, RightIntegrator = state.RightIntegrator,
            LeftPending = state.LeftPending, RightPending = state.RightPending,
            LastFmLeft = lastFmLeft, LastFmRight = lastFmRight, FilterLeft = (short)filterLeft, FilterRight = (short)filterRight
        });
    }

    public void SetFmRegister(long clock, ushort register, byte value)
    {
        FinishThrough(clock);
        if (Scene.Fm.Resources is { } resources)
        {
            if (register == 0x2A && Scene.Fm.DacEnabled && resources.BufferDac(clock, value, Scene.Fm, AddFmSample))
            {
                return;
            }
            resources.Flush(Scene.Fm, AddFmSample);
        }
        Scene.Fm.SetRegister(clock, register, value, AddFmSample);
    }

    public void WriteFm(long clock, int port, byte value)
    {
        FinishThrough(clock);
        Scene.Fm.Resources?.Flush(Scene.Fm, AddFmSample);
        Scene.Fm.Write(clock, port, value, AddFmSample);
    }

    public byte ReadFmStatus(long clock, int port)
    {
        FinishThrough(clock);
        Scene.Fm.Resources?.Flush(Scene.Fm, AddFmSample);
        return Scene.Fm.ReadStatus(clock, port, AddFmSample);
    }

    public void WritePsg(long clock, byte value)
    {
        FinishThrough(clock);
        Scene.Psg.Write(clock, value, ReceivePsgDelta);
        if (tones is not null)
        {
            var channel = Scene.Psg.SelectedChannel;
            tones.Write(clock, channel, Scene.Psg.Channel(channel));
        }
    }

    public void FinishThrough(long clock)
    {
        while (FrameStart + 896040 <= clock)
        {
            FinishFrame();
        }
    }

    public void FinishFrame()
    {
        var end = FrameStart + 896040;
        Scene.Psg.AdvanceTo(end, ReceivePsgDelta);
        tones?.Finish(end);
        Scene.Fm.Resources?.Flush(Scene.Fm, AddFmSample);
        Scene.Fm.AdvanceTo(end, AddFmSample);
        var samples = resampler.EndFrame(896040);
        for (var index = 0; index < samples.Length; index += 2)
        {
            filterLeft = unchecked(filterLeft * configuration.LowPassRange
                + samples[index] * (65536 - configuration.LowPassRange)) >> 16;
            filterRight = unchecked(filterRight * configuration.LowPassRange
                + samples[index + 1] * (65536 - configuration.LowPassRange)) >> 16;
            samples[index] = (short)filterLeft;
            samples[index + 1] = (short)filterRight;
        }
        FrameStart = end;
        output(end, samples);
    }

    private void ReceivePsgDelta(PsgDelta delta)
    {
        if (tones is not null)
        {
            tones.Delta(delta);
            return;
        }
        AddPsgDelta(delta);
    }

    private void AddPsgDelta(PsgDelta delta) =>
        resampler.AddDelta(checked((uint)(delta.Clock - FrameStart)), delta.Left, delta.Right);

    private void AddFmSample(long clock, FmChannelsSample sample)
    {
        var left = sample.Left * configuration.FmPreamp / 100;
        var right = sample.Right * configuration.FmPreamp / 100;
        resampler.AddDelta(checked((uint)(clock - FrameStart)), left - lastFmLeft, right - lastFmRight);
        lastFmLeft = left;
        lastFmRight = right;
    }
}
