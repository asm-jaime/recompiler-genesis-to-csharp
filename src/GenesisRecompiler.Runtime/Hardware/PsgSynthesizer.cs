using System.Numerics;

namespace GenesisRecompiler.Runtime.Hardware;

public readonly record struct PsgChannelState(int Register, int Amplitude, int LeftPreamp, int RightPreamp,
    int LeftOutput, int RightOutput, int PendingLeft, int PendingRight, int Polarity,
    long NextTransition, int Increment);

public sealed record PsgState(long Clock, int ZeroFrequencyIncrement, int NoiseShiftWidth,
    uint NoiseFeedbackMask, uint NoiseShiftRegister, int LatchedRegister, IReadOnlyList<PsgChannelState> Channels);

public readonly record struct PsgDelta(long Clock, int Channel, int Left, int Right);

public sealed class PsgSynthesizer
{
    private static readonly IReadOnlyList<int> amplitudes = Array.AsReadOnly(new[]
        { 2800, 2224, 1766, 1403, 1114, 885, 703, 558, 443, 352, 280, 222, 176, 140, 111, 0 });
    private readonly PsgChannelState[] channels;
    private PsgState state;

    public PsgSynthesizer(PsgState initial)
    {
        if (initial.Channels.Count != 4 || initial.Channels.Any(channel => channel.Increment <= 0))
        {
            throw new ArgumentException("Four PSG channels with positive counter increments are required.", nameof(initial));
        }
        channels = initial.Channels.ToArray();
        state = initial with { Channels = Array.AsReadOnly(channels) };
    }

    public static IReadOnlyList<int> Amplitudes => amplitudes;
    internal int SelectedChannel => state.LatchedRegister >> 1;
    internal PsgChannelState Channel(int index) => channels[index];
    public PsgState State => state with { Channels = Array.AsReadOnly(channels.ToArray()) };

    public static PsgState CreatePowerOnState(int leftPreamp = 150, int rightPreamp = 150) =>
        new(0, 240, 15, 9, 32768, 3, Enumerable.Range(0, 4).Select(channel =>
            new PsgChannelState(0, 0, leftPreamp, rightPreamp, 0, 0, 0, 0, -1, 0, channel switch
            {
                < 3 => 240,
                _ => 3840
            })).ToArray());

    public void AdvanceTo(long masterClock, Action<PsgDelta> output)
    {
        if (masterClock <= state.Clock)
        {
            return;
        }
        for (var channel = 0; channel < 4; channel++)
        {
            var current = channels[channel];
            if ((current.PendingLeft | current.PendingRight) != 0)
            {
                Emit(state.Clock, channel, current.PendingLeft, current.PendingRight, output);
                current = current with { PendingLeft = 0, PendingRight = 0 };
                channels[channel] = current;
            }
            var clock = current.NextTransition;
            var polarity = current.Polarity;
            var shift = state.NoiseShiftRegister;
            while (clock < masterClock)
            {
                polarity = -polarity;
                if (channel < 3)
                {
                    Emit(clock, channel, polarity * current.LeftOutput, polarity * current.RightOutput, output);
                }
                else if (polarity > 0)
                {
                    var previous = (int)(shift & 1);
                    var feedback = ((current.Register & 4) != 0) switch
                    {
                        true => BitOperations.PopCount(shift & state.NoiseFeedbackMask) & 1,
                        _ => previous
                    };
                    shift = (shift >> 1) | ((uint)feedback << state.NoiseShiftWidth);
                    var delta = (int)(shift & 1) - previous;
                    Emit(clock, channel, delta * current.LeftOutput, delta * current.RightOutput, output);
                }
                clock += current.Increment;
            }
            if (channel == 3)
            {
                state = state with { NoiseShiftRegister = shift };
            }
            channels[channel] = current with { NextTransition = clock, Polarity = polarity };
        }
        state = state with { Clock = state.Clock + ((masterClock - state.Clock + 239) / 240) * 240 };
    }

    public void Write(long masterClock, byte value, Action<PsgDelta> output)
    {
        AdvanceTo(masterClock, output);
        var index = ((value & 128) != 0) switch
        {
            true => (value >> 4) & 7,
            _ => state.LatchedRegister
        };
        state = state with { LatchedRegister = index };
        var channel = index >> 1;
        var current = channels[channel];
        if ((index & 1) != 0)
        {
            var amplitude = amplitudes[value & 15];
            var left = amplitude * current.LeftPreamp / 100;
            var right = amplitude * current.RightPreamp / 100;
            var high = channel switch
            {
                < 3 => current.Polarity > 0,
                _ => (state.NoiseShiftRegister & 1) != 0
            };
            channels[channel] = current with
            {
                Amplitude = amplitude, LeftOutput = left, RightOutput = right,
                PendingLeft = current.PendingLeft + (high switch
                {
                    true => left - current.LeftOutput,
                    _ => 0
                }),
                PendingRight = current.PendingRight + (high switch
                {
                    true => right - current.RightOutput,
                    _ => 0
                })
            };
            return;
        }
        if (index == 6)
        {
            var frequency = value & 3;
            var increment = frequency switch
            {
                3 => channels[2].Increment,
                _ => (16 << frequency) * 240
            };
            var high = (state.NoiseShiftRegister & 1) != 0;
            channels[3] = current with
            {
                Register = value, Increment = increment,
                NextTransition = frequency switch
                {
                    3 => channels[2].NextTransition,
                    _ => current.NextTransition
                },
                PendingLeft = current.PendingLeft - (high switch
                {
                    true => current.LeftOutput,
                    _ => 0
                }),
                PendingRight = current.PendingRight - (high switch
                {
                    true => current.RightOutput,
                    _ => 0
                })
            };
            state = state with { NoiseShiftRegister = 1u << state.NoiseShiftWidth };
            return;
        }
        var register = ((value & 128) != 0) switch
        {
            true => (current.Register & 0x3f0) | (value & 15),
            _ => (current.Register & 15) | ((value & 63) << 4)
        };
        var period = (register != 0) switch
        {
            true => register * 240,
            _ => state.ZeroFrequencyIncrement
        };
        channels[channel] = current with { Register = register, Increment = period };
        if (index == 4 && (channels[3].Register & 3) == 3)
        {
            channels[3] = channels[3] with { Increment = period };
        }
    }

    private void Emit(long clock, int channel, int left, int right, Action<PsgDelta> output)
    {
        if ((left | right | channels[channel].LeftOutput | channels[channel].RightOutput) != 0)
        {
            output(new PsgDelta(clock, channel, left, right));
        }
    }
}
