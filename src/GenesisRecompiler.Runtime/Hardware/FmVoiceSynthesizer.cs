namespace GenesisRecompiler.Runtime.Hardware;

public readonly record struct FmOperatorVoiceState(uint Phase, uint Increment, FmEnvelopeState Envelope,
    FmEnvelopeParameters Parameters, bool Key, int KeyScaleShift, int KeyScale, int AttackRate,
    int DecayRate, int SustainRate, int ReleaseRate, int Multiplier, int Detune, uint AmplitudeMask);

public sealed record FmVoiceState(int Channel, int Algorithm, int FeedbackShift,
    int FeedbackPrevious, int FeedbackCurrent, int Memory, uint Frequency, int KeyCode,
    uint BlockFrequency, int PhaseSensitivity, int AmplitudeShift, uint Amplitude,
    uint EnvelopeCounter, int EnvelopeDivider, IReadOnlyList<FmOperatorVoiceState> Operators);

public sealed record FmVoiceCheckpoint(FmVoiceState State, long NextSampleClock, ushort Address,
    byte FrequencyLatch, bool FrequencyDirty);

public sealed class FmVoiceSynthesizer
{
    private readonly FmVoiceOperator fmVoiceOperatorHelper = new();

    private static readonly int[] detune =
    [
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 2,
        2, 3, 3, 3, 4, 4, 4, 5, 5, 6, 6, 7, 8, 8, 8, 8,
        1, 1, 1, 1, 2, 2, 2, 2, 2, 3, 3, 3, 4, 4, 4, 5,
        5, 6, 6, 7, 8, 8, 9, 10, 11, 12, 13, 14, 16, 16, 16, 16,
        2, 2, 2, 2, 2, 3, 3, 3, 4, 4, 4, 5, 5, 6, 6, 7,
        8, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 20, 22, 22, 22, 22
    ];

    private static readonly int[] frequencyKeyCodes = [0, 0, 0, 0, 0, 0, 0, 1, 2, 3, 3, 3, 3, 3, 3, 3];
    private static readonly int[] amplitudeShifts = [8, 3, 1, 0];
    private static readonly int[] keyBits = [16, 64, 32, 128];
    private readonly FmVoiceEnvelope envelope;
    private readonly FmOperatorVoiceState[] operators;
    private FmVoiceState state;
    private ushort address;
    private byte frequencyLatch;
    private bool frequencyDirty;

    public FmVoiceSynthesizer(FmVoiceState initial, long nextSampleClock, ushort initialAddress, byte initialFrequencyLatch)
    {
        if (initial.Channel is < 0 or > 5)
        {
            throw new ArgumentOutOfRangeException(nameof(initial));
        }
        ValidateAlgorithm(initial.Algorithm);
        if (initial.PhaseSensitivity != 0)
        {
            throw new NotSupportedException("LFO phase modulation requires original voice evidence.")
            {
                HelpLink = "unreachable: U5305 (coverage-refusal-owners)"
            };
        }
        operators = initial.Operators.ToArray();
        envelope = new FmVoiceEnvelope(initial.EnvelopeCounter, initial.EnvelopeDivider,
            operators.Select(value => value.Parameters).ToArray(), operators.Select(value => value.Envelope).ToArray());
        state = initial with { Operators = Array.AsReadOnly(operators) };
        NextSampleClock = nextSampleClock;
        address = initialAddress;
        frequencyLatch = initialFrequencyLatch;
        frequencyDirty = operators[0].Increment == uint.MaxValue;
    }

    public long NextSampleClock { get; private set; }
    public FmVoiceState State => state;

    public FmVoiceSynthesizer(FmVoiceCheckpoint checkpoint)
        : this(checkpoint.State, checkpoint.NextSampleClock, checkpoint.Address, checkpoint.FrequencyLatch)
    {
        frequencyDirty = checkpoint.FrequencyDirty;
    }

    public FmVoiceCheckpoint CaptureState() => new(state with { Operators = operators.ToArray() },
        NextSampleClock, address, frequencyLatch, frequencyDirty);

    public void AdvanceTo(long masterClock, Action<long, int> output)
    {
        while (NextSampleClock < masterClock)
        {
            var sample = GenerateSample();
            output(NextSampleClock, sample);
            NextSampleClock += 1008;
        }
    }

    public void Write(long masterClock, int port, byte value, Action<long, int> output)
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
        AdvanceTo(masterClock, output);
        if (address < 0x30)
        {
            WriteMode(value);
            return;
        }
        var channel = address & 3;
        if (channel == 3)
        {
            return;
        }
        if (address >= 256)
        {
            channel += 3;
        }
        var slot = (address >> 2) & 3;
        if ((address & 0xf0) == 0xa0 && slot == 1)
        {
            frequencyLatch = (byte)(value & 63);
            return;
        }
        if (channel != state.Channel)
        {
            return;
        }
        WriteVoiceRegister(slot, value);
    }

    private int GenerateSample()
    {
        if (frequencyDirty)
        {
            RefreshFrequency();
        }
        var feedback = state.FeedbackShift switch
        {
            < 10 => (state.FeedbackPrevious + state.FeedbackCurrent) >> state.FeedbackShift,
            _ => 0
        };
        var first = OperatorOutput(0, feedback, true, state.Algorithm == 7);
        var third = OperatorOutput(1, state.Algorithm switch
        {
            0 or 1 or 2 or 5 => state.Memory,
            _ => 0
        }, false, state.Algorithm is 5 or 6 or 7);
        var second = OperatorOutput(2, state.Algorithm switch
        {
            1 or 2 or 7 => 0,
            _ => first
        }, false, state.Algorithm is 4 or 5 or 6 or 7);
        var fourth = OperatorOutput(3, state.Algorithm switch { 2 => first + third, 3 => state.Memory + third, 5 => first, 6 or 7 => 0, _ => third }, false, true);
        state = state with
        {
            FeedbackPrevious = state.FeedbackCurrent,
            FeedbackCurrent = first,
            Memory = state.Algorithm switch { 0 or 2 or 3 => second, 1 => first + second, 5 => first, _ => state.Memory }
        };
        for (var slot = 0; slot < 4; slot++)
        {
            operators[slot] = operators[slot] with { Phase = unchecked(operators[slot].Phase + operators[slot].Increment) };
        }
        envelope.ClockSample();
        for (var slot = 0; slot < 4; slot++)
        {
            operators[slot] = operators[slot] with { Envelope = envelope.OperatorState(slot) };
        }
        state = state with { EnvelopeCounter = envelope.EnvelopeCounter, EnvelopeDivider = envelope.SampleDivider };
        return state.Algorithm switch { 4 => second + fourth, 5 or 6 => second + third + fourth, 7 => first + second + third + fourth, _ => fourth };
    }

    private int OperatorOutput(int slot, int modulation, bool feedback, bool carrier)
    {
        var value = operators[slot];
        var attenuation = (uint)value.Envelope.Output + ((state.Amplitude >> state.AmplitudeShift) & value.AmplitudeMask);
        return this.fmVoiceOperatorHelper.Calculate(value.Phase, attenuation, unchecked((uint)modulation),
            carrier switch
            {
                true => 0xffffffe0,
                _ => uint.MaxValue
            }, feedback);
    }

    private void WriteMode(byte value)
    {
        if (address == 0x22)
        {
            if ((value & 8) != 0)
            {
                throw new NotSupportedException("LFO requires original voice evidence.")
                {
                    HelpLink = "unreachable: U5306 (coverage-refusal-owners)"
                };
            }
            state = state with { Amplitude = 126 };
        }
        if (address == 0x27 && (value & 0xc0) != 0)
        {
            throw new NotSupportedException("Three-slot and CSM modes belong to FM channel proof.")
            {
                HelpLink = "unreachable: U5307 (coverage-refusal-owners)"
            };
        }
        if (address != 0x28)
        {
            return;
        }
        var channel = value & 3;
        if (channel == 3)
        {
            return;
        }
        if ((value & 4) != 0)
        {
            channel += 3;
        }
        if (channel != state.Channel)
        {
            return;
        }
        for (var slot = 0; slot < 4; slot++)
        {
            var key = (value & keyBits[slot]) != 0;
            var current = operators[slot];
            if (key && !current.Key)
            {
                envelope.KeyOn(slot, current.AttackRate + current.KeyScale >= 94);
                current = current with { Phase = 0 };
            }
            if ((key is false) && current.Key)
            {
                envelope.KeyOff(slot);
            }
            operators[slot] = current with { Key = key, Envelope = envelope.OperatorState(slot) };
        }
    }

    private void WriteVoiceRegister(int slot, byte value)
    {
        var current = operators[slot];
        var parameters = current.Parameters;
        var updateOutput = false;
        var checkSustain = false;
        switch (address & 0xf0)
        {
            case 0x30:
                current = current with { Multiplier = (value & 15) switch
                {
                    0 => 1,
                    _ => (value & 15) * 2
                }, Detune = (value >> 4) & 7 };
                frequencyDirty = true;
                break;
            case 0x40:
                parameters = parameters with { TotalLevel = (value & 127) << 3 };
                updateOutput = true;
                break;
            case 0x50:
                var shift = 3 - (value >> 6);
                frequencyDirty |= shift != current.KeyScaleShift;
                current = current with { AttackRate = Rate(value), KeyScaleShift = shift };
                break;
            case 0x60:
                current = current with { DecayRate = Rate(value), AmplitudeMask = (value & 128) switch
                {
                    0 => 0,
                    _ => uint.MaxValue
                } };
                break;
            case 0x70:
                current = current with { SustainRate = Rate(value) };
                break;
            case 0x80:
                parameters = parameters with { SustainLevel = (value >> 4) switch
                {
                    15 => 992,
                    _ => (value >> 4) * 32
                } };
                current = current with { ReleaseRate = 34 + (value & 15) * 4 };
                checkSustain = true;
                break;
            case 0x90:
                parameters = parameters with { Ssg = (byte)(value & 15) };
                updateOutput = true;
                break;
            case 0xa0:
                if (slot != 0)
                {
                    return;
                }
                var number = ((frequencyLatch & 7) << 8) + value;
                var block = frequencyLatch >> 3;
                state = state with
                {
                    Frequency = (uint)((number << block) >> 1), KeyCode = (block << 2) | frequencyKeyCodes[number >> 7],
                    BlockFrequency = (uint)((block << 11) | number)
                };
                frequencyDirty = true;
                return;
            case 0xb0:
                if (slot == 0)
                {
                    ValidateAlgorithm(value & 7);
                    state = state with { Algorithm = value & 7, FeedbackShift = 10 - ((value >> 3) & 7) };
                }
                if (slot == 1)
                {
                    if ((value & 7) != 0)
                    {
                        throw new NotSupportedException("LFO phase modulation requires original voice evidence.")
                        {
                            HelpLink = "unreachable: U5308 (coverage-refusal-owners)"
                        };
                    }
                    state = state with { AmplitudeShift = amplitudeShifts[(value >> 4) & 3] };
                }
                return;
            default:
                return;
        }
        current = current with { Parameters = parameters };
        current = current with { Parameters = parameters with { Rates = Rates(current) } };
        envelope.ConfigureOperator(slot, current.Parameters, updateOutput, checkSustain);
        operators[slot] = current with { Envelope = envelope.OperatorState(slot) };
    }

    private void RefreshFrequency()
    {
        for (var slot = 0; slot < 4; slot++)
        {
            var current = operators[slot];
            var offset = detune[(current.Detune & 3) * 32 + state.KeyCode];
            if (current.Detune >= 4)
            {
                offset = -offset;
            }
            var frequency = unchecked(state.Frequency + (uint)offset) & 0x1ffff;
            var scale = state.KeyCode >> current.KeyScaleShift;
            current = current with { Increment = (frequency * (uint)current.Multiplier) >> 1, KeyScale = scale };
            current = current with { Parameters = current.Parameters with { Rates = Rates(current) } };
            envelope.ConfigureOperator(slot, current.Parameters, false, false);
            operators[slot] = current;
        }
        frequencyDirty = false;
    }

    private static int Rate(byte value) => (value & 31) switch
    {
        0 => 0,
        _ => 32 + ((value & 31) << 1)
    };

    private static FmEnvelopeRates Rates(FmOperatorVoiceState value)
    {
        var attack = EnvelopeRate(value.AttackRate + value.KeyScale, true);
        var decay = EnvelopeRate(value.DecayRate + value.KeyScale, false);
        var sustain = EnvelopeRate(value.SustainRate + value.KeyScale, false);
        var release = EnvelopeRate(value.ReleaseRate + value.KeyScale, false);
        return new FmEnvelopeRates(attack.Shift, attack.Pattern, decay.Shift, decay.Pattern,
            sustain.Shift, sustain.Pattern, release.Shift, release.Pattern);
    }

    private static (int Shift, int Pattern) EnvelopeRate(int rate, bool attack)
    {
        if (attack && rate >= 94)
        {
            return (0, 144);
        }
        if (rate < 34)
        {
            return (11, 144);
        }
        if (rate < 80)
        {
            return (Math.Max(0, 11 - ((rate - 32) >> 2)), (rate & 3) * 8);
        }
        if (rate < 92)
        {
            return (0, (4 + ((rate - 80) >> 2) * 4 + (rate & 3)) * 8);
        }
        return (0, 128);
    }

    private static void ValidateAlgorithm(int algorithm)
    {
        if (algorithm is < 0 or > 7)
        {
            throw new NotSupportedException($"FM algorithm {algorithm} requires original voice evidence.")
            {
                HelpLink = "owner: refusal-audio-remainders (2503)"
            };
        }
    }
}
