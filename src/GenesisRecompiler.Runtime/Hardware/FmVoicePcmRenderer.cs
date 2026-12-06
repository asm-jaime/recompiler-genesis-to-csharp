namespace GenesisRecompiler.Runtime.Hardware;

public sealed record FmVoicePcmInitialState(uint MasterClock, int SampleRate, ulong ResamplerOffset,
    int LeftIntegrator, int RightIntegrator, IReadOnlyList<int> LeftPending, IReadOnlyList<int> RightPending,
    int LastLeft, int LastRight, short FilterLeft, short FilterRight, int LowPassRange, int FmPreamp,
    bool PanLeft, bool PanRight, ushort Address);

public sealed class FmVoicePcmRenderer
{
    private readonly FmVoiceSynthesizer voice;
    private readonly BandLimitedStereoResampler resampler;
    private readonly int lowPassRange;
    private readonly int preamp;
    private long frameStart;
    private int lastLeft;
    private int lastRight;
    private int filterLeft;
    private int filterRight;
    private bool panLeft;
    private bool panRight;
    private ushort address;

    public FmVoicePcmRenderer(FmVoiceSynthesizer voice, long frameStartClock, FmVoicePcmInitialState initial)
    {
        this.voice = voice;
        frameStart = frameStartClock;
        lowPassRange = initial.LowPassRange;
        preamp = initial.FmPreamp;
        resampler = new BandLimitedStereoResampler(initial);
        lastLeft = initial.LastLeft;
        lastRight = initial.LastRight;
        filterLeft = initial.FilterLeft;
        filterRight = initial.FilterRight;
        panLeft = initial.PanLeft;
        panRight = initial.PanRight;
        address = initial.Address;
    }

    public ulong ResamplerFactor => resampler.Factor;

    public void Write(long masterClock, int port, byte value)
    {
        if (masterClock < frameStart || masterClock >= frameStart + 896040)
        {
            throw new ArgumentOutOfRangeException(nameof(masterClock));
        }
        voice.Write(masterClock, port, value, AddSample);
        if ((port & 1) == 0)
        {
            address = (ushort)(value | (port switch
        {
            2 => 256,
            _ => 0
        }));
        }
        else if (address == 0xb4 + voice.State.Channel % 3 + (voice.State.Channel switch
        {
            >= 3 => 256,
            _ => 0
        }))
        {
            panLeft = (value & 128) != 0;
            panRight = (value & 64) != 0;
        }
    }

    public short[] FinishFrame()
    {
        voice.AdvanceTo(frameStart + 896040, AddSample);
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

    private void AddSample(long clock, int raw)
    {
        var clipped = Math.Clamp(raw, -8192, 8191);
        var left = (panLeft switch
        {
            true => clipped,
            _ => 0
        }) + 640 + (clipped switch
        {
            < 0 => -(panLeft switch
            {
                true => 96,
                _ => 128
            }),
            _ => 128
        });
        var right = (panRight switch
        {
            true => clipped,
            _ => 0
        }) + 640 + (clipped switch
        {
            < 0 => -(panRight switch
            {
                true => 96,
                _ => 128
            }),
            _ => 128
        });
        left = left * preamp / 100;
        right = right * preamp / 100;
        resampler.AddDelta((uint)(clock - frameStart), left - lastLeft, right - lastRight);
        lastLeft = left;
        lastRight = right;
    }
}

internal sealed class BandLimitedStereoResampler
{
    private const ulong timeUnit = 1UL << 52;
    private readonly int[] left;
    private readonly int[] right;
    private ulong offset;
    private int leftIntegrator;
    private int rightIntegrator;

    public BandLimitedStereoResampler(FmVoicePcmInitialState initial)
        : this(initial.MasterClock, initial.SampleRate, initial.ResamplerOffset, initial.LeftIntegrator,
            initial.RightIntegrator, initial.LeftPending, initial.RightPending)
    {
    }

    public BandLimitedStereoResampler(uint masterClock, int sampleRate, ulong initialOffset,
        int initialLeftIntegrator, int initialRightIntegrator, IReadOnlyList<int> initialLeftPending,
        IReadOnlyList<int> initialRightPending)
    {
        Factor = (ulong)Math.Ceiling(timeUnit * (double)sampleRate / masterClock);
        offset = initialOffset;
        leftIntegrator = initialLeftIntegrator;
        rightIntegrator = initialRightIntegrator;
        left = new int[sampleRate / 10 + 18];
        right = new int[left.Length];
        initialLeftPending.ToArray().CopyTo(left, 0);
        initialRightPending.ToArray().CopyTo(right, 0);
    }

    public ulong Factor { get; }

    public (ulong Offset, int LeftIntegrator, int RightIntegrator, int[] LeftPending, int[] RightPending) CaptureState() =>
        (offset, leftIntegrator, rightIntegrator, left.ToArray(), right.ToArray());

    public void AddDelta(uint time, int deltaLeft, int deltaRight)
    {
        if ((deltaLeft | deltaRight) == 0)
        {
            return;
        }
        var position = (uint)(((ulong)time * Factor + offset) >> 32);
        var phase = (int)((position >> 15) & 31);
        var interpolation = (int)(position & 32767);
        var at = (int)(position >> 20);
        AddChannel(left, at, phase, interpolation, deltaLeft);
        AddChannel(right, at, phase, interpolation, deltaRight);
    }

    public short[] EndFrame(uint cycles)
    {
        offset += cycles * Factor;
        var count = (int)(offset >> 52);
        var output = new short[count * 2];
        for (var index = 0; index < count; index++)
        {
            var sampleLeft = Math.Clamp(leftIntegrator >> 15, -32768, 32767);
            leftIntegrator = unchecked(leftIntegrator + left[index] - (sampleLeft << 6));
            var sampleRight = Math.Clamp(rightIntegrator >> 15, -32768, 32767);
            rightIntegrator = unchecked(rightIntegrator + right[index] - (sampleRight << 6));
            output[index * 2] = (short)sampleLeft;
            output[index * 2 + 1] = (short)sampleRight;
        }
        offset -= (ulong)count * timeUnit;
        Array.Copy(left, count, left, 0, 18);
        Array.Copy(right, count, right, 0, 18);
        Array.Clear(left, 18, count);
        Array.Clear(right, 18, count);
        return output;
    }

    private static void AddChannel(int[] buffer, int at, int phase, int interpolation, int delta)
    {
        var second = unchecked(delta * interpolation) >> 15;
        var first = delta - second;
        for (var index = 0; index < 8; index++)
        {
            buffer[at + index] = unchecked(buffer[at + index] + coefficients[phase * 8 + index] * first
                + coefficients[(phase + 1) * 8 + index] * second);
            buffer[at + 8 + index] = unchecked(buffer[at + 8 + index] + coefficients[(32 - phase) * 8 + 7 - index] * first
                + coefficients[(31 - phase) * 8 + 7 - index] * second);
        }
    }

    private static readonly short[] coefficients =
    [
        43, -115, 350, -488, 1136, -914, 5861, 21022,
        44, -118, 348, -473, 1076, -799, 5274, 21001,
        45, -121, 344, -454, 1011, -677, 4706, 20936,
        46, -122, 336, -431, 942, -549, 4156, 20829,
        47, -123, 327, -404, 868, -418, 3629, 20679,
        47, -122, 316, -375, 792, -285, 3124, 20488,
        47, -120, 303, -344, 714, -151, 2644, 20256,
        46, -117, 289, -310, 634, -17, 2188, 19985,
        46, -114, 273, -275, 553, 117, 1758, 19675,
        44, -108, 255, -237, 471, 247, 1356, 19327,
        43, -103, 237, -199, 390, 373, 981, 18944,
        42, -98, 218, -160, 310, 495, 633, 18527,
        40, -91, 198, -121, 231, 611, 314, 18078,
        38, -84, 178, -81, 153, 722, 22, 17599,
        36, -76, 157, -43, 80, 824, -241, 17092,
        34, -68, 135, -3, 8, 919, -476, 16558,
        32, -61, 115, 34, -60, 1006, -683, 16001,
        29, -52, 94, 70, -123, 1083, -862, 15422,
        27, -44, 73, 106, -184, 1152, -1015, 14824,
        25, -36, 53, 139, -239, 1211, -1142, 14210,
        22, -27, 34, 170, -290, 1261, -1244, 13582,
        20, -20, 16, 199, -335, 1301, -1322, 12942,
        18, -12, -3, 226, -375, 1331, -1376, 12293,
        15, -4, -19, 250, -410, 1351, -1408, 11638,
        13, 3, -35, 272, -439, 1361, -1419, 10979,
        11, 9, -49, 292, -464, 1362, -1410, 10319,
        9, 16, -63, 309, -483, 1354, -1383, 9660,
        7, 22, -75, 322, -496, 1337, -1339, 9005,
        6, 26, -85, 333, -504, 1312, -1280, 8355,
        4, 31, -94, 341, -507, 1278, -1205, 7713,
        3, 35, -102, 347, -506, 1238, -1119, 7082,
        1, 40, -110, 350, -499, 1190, -1021, 6464,
        0, 43, -115, 350, -488, 1136, -914, 5861,
    ];
}
