namespace GenesisRecompiler.Runtime.Hardware;

public enum FmEnvelopePhase
{
    Off,
    Release,
    Sustain,
    Decay,
    Attack
}

public readonly record struct FmEnvelopeRates(int AttackShift, int AttackPattern, int DecayShift,
    int DecayPattern, int SustainShift, int SustainPattern, int ReleaseShift, int ReleasePattern);

public readonly record struct FmEnvelopeParameters(int TotalLevel, int SustainLevel, byte Ssg,
    FmEnvelopeRates Rates);

public readonly record struct FmEnvelopeState(FmEnvelopePhase Phase, int Attenuation, int Output);

public sealed class FmVoiceEnvelope
{
    private static readonly byte[] increments =
    [
        0, 1, 0, 1, 0, 1, 0, 1,
        0, 1, 0, 1, 1, 1, 0, 1,
        0, 1, 1, 1, 0, 1, 1, 1,
        0, 1, 1, 1, 1, 1, 1, 1,
        1, 1, 1, 1, 1, 1, 1, 1,
        1, 1, 1, 2, 1, 1, 1, 2,
        1, 2, 1, 2, 1, 2, 1, 2,
        1, 2, 2, 2, 1, 2, 2, 2,
        2, 2, 2, 2, 2, 2, 2, 2,
        2, 2, 2, 4, 2, 2, 2, 4,
        2, 4, 2, 4, 2, 4, 2, 4,
        2, 4, 4, 4, 2, 4, 4, 4,
        4, 4, 4, 4, 4, 4, 4, 4,
        4, 4, 4, 8, 4, 4, 4, 8,
        4, 8, 4, 8, 4, 8, 4, 8,
        4, 8, 8, 8, 4, 8, 8, 8,
        8, 8, 8, 8, 8, 8, 8, 8,
        16, 16, 16, 16, 16, 16, 16, 16,
        0, 0, 0, 0, 0, 0, 0, 0
    ];

    private readonly FmEnvelopeParameters[] parameters;
    private readonly FmEnvelopeState[] states;

    public FmVoiceEnvelope(uint envelopeCounter, int sampleDivider,
        IReadOnlyList<FmEnvelopeParameters> operatorParameters, IReadOnlyList<FmEnvelopeState> initialStates)
    {
        if (operatorParameters.Count != 4 || initialStates.Count != 4)
        {
            throw new ArgumentException("An FM voice has four operators.");
        }
        if (operatorParameters.Any(value => value.Ssg != 0))
        {
            throw new NotSupportedException("SSG envelopes require original sample evidence.")
            {
                HelpLink = "unreachable: U5303 (coverage-refusal-owners)"
            };
        }
        EnvelopeCounter = envelopeCounter;
        SampleDivider = sampleDivider;
        parameters = operatorParameters.ToArray();
        states = initialStates.ToArray();
    }

    public uint EnvelopeCounter { get; private set; }
    public int SampleDivider { get; private set; }
    public FmEnvelopeState OperatorState(int slot) => states[slot];

    internal void ConfigureOperator(int slot, FmEnvelopeParameters configuration, bool updateOutput, bool checkSustain)
    {
        if (configuration.Ssg != 0)
        {
            throw new NotSupportedException("SSG envelopes require original sample evidence.")
            {
                HelpLink = "unreachable: U5304 (coverage-refusal-owners)"
            };
        }
        parameters[slot] = configuration;
        var state = states[slot];
        if (checkSustain && state.Phase == FmEnvelopePhase.Decay && state.Attenuation >= configuration.SustainLevel)
        {
            state = state with { Phase = FmEnvelopePhase.Sustain };
        }
        if (updateOutput)
        {
            state = state with { Output = state.Attenuation + configuration.TotalLevel };
        }
        states[slot] = state;
    }

    internal void KeyOn(int slot, bool instantAttack)
    {
        var state = states[slot];
        var attenuation = instantAttack switch
        {
            true => 0,
            _ => state.Attenuation
        };
        var phase = attenuation switch
        {
            <= 0 => parameters[slot].SustainLevel switch
            {
                0 => FmEnvelopePhase.Sustain,
                _ => FmEnvelopePhase.Decay
            },
            _ => FmEnvelopePhase.Attack
        };
        states[slot] = new FmEnvelopeState(phase, attenuation, attenuation + parameters[slot].TotalLevel);
    }

    internal void KeyOff(int slot)
    {
        if (states[slot].Phase > FmEnvelopePhase.Release)
        {
            states[slot] = states[slot] with { Phase = FmEnvelopePhase.Release };
        }
    }

    public void ClockSample()
    {
        SampleDivider++;
        if (SampleDivider < 3)
        {
            return;
        }
        SampleDivider = 0;
        EnvelopeCounter++;
        if (EnvelopeCounter == 4096)
        {
            EnvelopeCounter = 1;
        }
        for (var slot = 0; slot < 4; slot++)
        {
            AdvanceOperator(slot);
        }
    }

    private void AdvanceOperator(int slot)
    {
        var state = states[slot];
        var configuration = parameters[slot];
        var rates = configuration.Rates;
        var (shift, pattern) = state.Phase switch
        {
            FmEnvelopePhase.Attack => (rates.AttackShift, rates.AttackPattern),
            FmEnvelopePhase.Decay => (rates.DecayShift, rates.DecayPattern),
            FmEnvelopePhase.Sustain => (rates.SustainShift, rates.SustainPattern),
            FmEnvelopePhase.Release => (rates.ReleaseShift, rates.ReleasePattern),
            FmEnvelopePhase.Off => (0, 144),
            _ => throw new ArgumentOutOfRangeException(nameof(state.Phase))
        };
        if (state.Phase == FmEnvelopePhase.Off || (EnvelopeCounter & ((1u << shift) - 1)) != 0)
        {
            return;
        }
        var increment = increments[pattern + ((EnvelopeCounter >> shift) & 7)];
        var attenuation = state.Attenuation;
        var phase = state.Phase;
        if (phase == FmEnvelopePhase.Attack)
        {
            attenuation += (~attenuation * increment) >> 4;
            if (attenuation <= 0)
            {
                attenuation = 0;
                phase = configuration.SustainLevel switch
                {
                    0 => FmEnvelopePhase.Sustain,
                    _ => FmEnvelopePhase.Decay
                };
            }
        }
        else
        {
            attenuation += increment;
            if (phase == FmEnvelopePhase.Decay && attenuation >= configuration.SustainLevel)
            {
                phase = FmEnvelopePhase.Sustain;
            }
            if (state.Phase == FmEnvelopePhase.Sustain && attenuation >= 1023)
            {
                attenuation = 1023;
            }
            if (phase == FmEnvelopePhase.Release && attenuation >= 1023)
            {
                attenuation = 1023;
                phase = FmEnvelopePhase.Off;
            }
        }
        states[slot] = new FmEnvelopeState(phase, attenuation, attenuation + configuration.TotalLevel);
    }
}
