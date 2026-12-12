using System.Security.Cryptography;

namespace GenesisRecompiler.Runtime.Hardware;

internal sealed class FmResources(SoundResources resources, uint masterClock)
{
    private readonly SoundResources.Voice[] voices = Enumerable.Range(0, 6)
        .Select(_ => new SoundResources.Voice(resources, masterClock)).ToArray();
    private readonly SoundResources.Voice dac = new(resources, masterClock);
    private readonly byte[][] instruments = Enumerable.Range(0, 6).Select(_ => new byte[48]).ToArray();
    private const int PrefixLength = 16;
    private readonly byte[] prefix = new byte[PrefixLength];
    private readonly long[] clocks = new long[PrefixLength];
    private byte? steadyValue;
    private int rendered;
    private readonly long idleClocks = masterClock / 100;
    private int prefixLength;
    private long lastWrite;

    public bool BufferDac(long clock, byte value, FmChannelsSynthesizer synthesizer, Action<long, FmChannelsSample> output)
    {
        if (clock - lastWrite >= idleClocks)
        {
            Flush(synthesizer, output);
            synthesizer.AdvanceTo(clock, output);
            EndDac(clock);
        }

        lastWrite = clock;
        if (prefixLength == prefix.Length || value == steadyValue)
        {
            return false;
        }

        steadyValue = null;
        prefix[prefixLength] = value;
        clocks[prefixLength++] = clock;
        if (prefixLength == prefix.Length)
        {
            if (prefix.AsSpan().IndexOfAnyExcept(value) < 0)
            {
                Flush(synthesizer, output);
                EndDac(clock);
                steadyValue = value;
                return true;
            }

            var start = clocks[rendered];
            synthesizer.AdvanceTo(start, output);
            dac.Start($"dac-{Convert.ToHexString(prefix)}", start);
            Flush(synthesizer, output);
        }
        return true;
    }

    public void Flush(FmChannelsSynthesizer synthesizer, Action<long, FmChannelsSample> output)
    {
        while (rendered < prefixLength)
        {
            synthesizer.SetRegister(clocks[rendered], 0x2A, prefix[rendered], output);
            rendered++;
        }
    }

    public void SetRegister(long clock, ushort register, byte value, bool dacEnabled, FmVoiceSynthesizer[] channels)
    {
        if (register == 0x2B)
        {
            if (dacEnabled is false)
            {
                EndDac(clock);
            }
            else
            {
                voices[5].Start(null, clock);
            }
            return;
        }
        if (register == 0x28 && (value & 3) != 3)
        {
            var channel = (value & 3) + 3 * ((value >> 2) & 1);
            var keys = value >> 4;
            if (keys == 0 || (channel == 5 && dacEnabled))
            {
                voices[channel].Start(null, clock);
                return;
            }

            var instrument = Convert.ToHexString(SHA256.HashData(instruments[channel]))[..16];
            var pitch = channels[channel].State.BlockFrequency;
            voices[channel].Start($"fm{channel + 1}-{pitch:X4}-{keys:X}-{instrument}", clock);
        }
        if ((register & 255) is >= 0x30 and <= 0xB3 && (register & 3) != 3)
        {
            var channel = (register & 3) + 3 * (register >> 8);
            var parameter = (register & 255) >> 2;
            if (instruments[channel][parameter] != value || (register & 0xFC) == 0xA0)
            {
                voices[channel].Start(null, clock);
            }
            instruments[channel][parameter] = value;
        }
    }

    public int Sample(int channel, long clock, int original, bool dacEnabled)
    {
        if (channel == 5 && dacEnabled)
        {
            if (prefixLength != 0 && clock - lastWrite >= idleClocks)
            {
                EndDac(clock);
            }
            return dac.Sample(clock, original);
        }
        return voices[channel].Sample(clock, original);
    }

    private void EndDac(long clock)
    {
        steadyValue = null;
        rendered = 0;
        prefixLength = 0;
        dac.Start(null, clock);
    }
}
