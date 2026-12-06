namespace GenesisRecompiler.Runtime.Hardware;

public sealed record PsgPcmInitialState(uint MasterClock, int SampleRate, ulong ResamplerOffset,
    int LeftIntegrator, int RightIntegrator, IReadOnlyList<int> LeftPending, IReadOnlyList<int> RightPending,
    short FilterLeft, short FilterRight, int LowPassRange, bool HighQuality);

public sealed class PsgPcmRenderer
{
    private readonly PsgSynthesizer synthesizer;
    private readonly BandLimitedStereoResampler resampler;
    private readonly int lowPassRange;
    private long frameStart;
    private int filterLeft;
    private int filterRight;

    public PsgPcmRenderer(PsgSynthesizer synthesizer, long frameStartClock, PsgPcmInitialState initial)
    {
        if (initial.HighQuality is false)
        {
            throw new NotSupportedException("Linear PSG resampling requires original evidence.")
            {
                HelpLink = "owner: refusal-audio-remainders (2503)"
            };
        }
        this.synthesizer = synthesizer;
        frameStart = frameStartClock;
        lowPassRange = initial.LowPassRange;
        filterLeft = initial.FilterLeft;
        filterRight = initial.FilterRight;
        resampler = new BandLimitedStereoResampler(initial.MasterClock, initial.SampleRate, initial.ResamplerOffset,
            initial.LeftIntegrator, initial.RightIntegrator, initial.LeftPending, initial.RightPending);
    }

    public ulong ResamplerFactor => resampler.Factor;

    public void Write(long masterClock, byte value)
    {
        if (masterClock < frameStart)
        {
            throw new ArgumentOutOfRangeException(nameof(masterClock));
        }
        synthesizer.Write(masterClock, value, AddDelta);
    }

    public short[] FinishFrame()
    {
        synthesizer.AdvanceTo(frameStart + 896040, AddDelta);
        var output = resampler.EndFrame(896040);
        for (var index = 0; index < output.Length; index += 2)
        {
            filterLeft = unchecked(filterLeft * lowPassRange + output[index] * (65536 - lowPassRange)) >> 16;
            filterRight = unchecked(filterRight * lowPassRange + output[index + 1] * (65536 - lowPassRange)) >> 16;
            output[index] = (short)filterLeft;
            output[index + 1] = (short)filterRight;
        }
        frameStart += 896040;
        return output;
    }

    private void AddDelta(PsgDelta delta) =>
        resampler.AddDelta(checked((uint)(delta.Clock - frameStart)), delta.Left, delta.Right);
}
