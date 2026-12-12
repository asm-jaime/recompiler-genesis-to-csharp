using FluentAssertions;
using GenesisRecompiler.Runtime.Hardware;

namespace GenesisRecompiler.Tests;

public sealed class FmSynthesizerTests
{
    private const long SampleClocks = 1008;

    [Test]
    public void fm_synthesizer_should_play_dac_samples_on_channel_six_when_the_dac_is_enabled()
    {
        // Arrange
        var synthesizer = PowerOn();
        var last = new FmChannelsSample();
        Register(synthesizer, 0, 0x2B, 0x80);
        Register(synthesizer, 0, 0x2A, 0xC0);

        // Act
        synthesizer.AdvanceTo(SampleClocks * 4, (_, sample) => last = sample);

        // Assert
        last.Channel5.Should().Be(0x40 << 6);
    }

    [Test]
    public void fm_synthesizer_should_lower_the_lfo_amplitude_one_step_every_108_samples_at_the_slowest_rate()
    {
        // Arrange
        var synthesizer = PowerOn();
        Register(synthesizer, 0, 0x22, 0x08);

        // Act
        synthesizer.AdvanceTo(SampleClocks * 1080, (_, _) => { });

        // Assert
        synthesizer.Voices.First().Amplitude.Should().Be((10 ^ 63) << 1);
    }

    [Test]
    public void fm_synthesizer_should_raise_the_pitch_in_the_first_quarter_of_the_lfo_when_phase_modulation_is_set()
    {
        // Arrange
        var steady = PowerOn();
        var modulated = PowerOn();
        foreach (var synthesizer in new[] { steady, modulated })
        {
            Register(synthesizer, 0, 0x30, 0x01);
            Register(synthesizer, 0, 0xA4, 0x22);
            Register(synthesizer, 0, 0xA0, 0x69);
        }

        Register(modulated, 0, 0x22, 0x0F);
        Register(modulated, 0, 0xB4, 0xC7);

        // Act
        steady.AdvanceTo(SampleClocks * 100, (_, _) => { });
        modulated.AdvanceTo(SampleClocks * 100, (_, _) => { });

        // Assert
        var steadyPhase = steady.Voices.First().Operators[0].Phase;
        modulated.Voices.First().Operators[0].Phase.Should().BeGreaterThan(steadyPhase);
    }

    [Test]
    public void fm_synthesizer_should_advance_all_six_voices_without_allocating_per_sample()
    {
        // Arrange
        var synthesizer = PowerOn();
        Action<long, FmChannelsSample> discard = (_, _) => { };
        synthesizer.AdvanceTo(SampleClocks, discard);
        var before = GC.GetAllocatedBytesForCurrentThread();

        // Act
        synthesizer.AdvanceTo(SampleClocks * 1000, discard);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        allocated.Should().Be(0);
    }

    private void Register(FmChannelsSynthesizer synthesizer, int bank, byte register, byte value)
    {
        synthesizer.Write(0, bank * 2, register, (_, _) => { });
        synthesizer.Write(0, bank * 2 + 1, value, (_, _) => { });
    }

    private FmChannelsSynthesizer PowerOn()
    {
        var parameters = new FmEnvelopeParameters(0, 0, 0, new FmEnvelopeRates(11, 144, 11, 144, 11, 144, 11, 16));
        var silentOperator = new FmOperatorVoiceState(0, uint.MaxValue, new FmEnvelopeState(FmEnvelopePhase.Off, 1023, 1023), parameters,
            false, 3, 0, 0, 0, 0, 34, 1, 0, 0);
        var voices = Enumerable.Range(0, 6).Select(channel => new FmVoiceState(channel, 0, 10, 0, 0, 0, 0, 0, 0, 0, 8, 126, 0, 0,
            Enumerable.Range(0, 4).Select(_ => silentOperator).ToArray())).ToArray();
        var pans = Enumerable.Repeat(true, 6).ToArray();
        return new FmChannelsSynthesizer(voices, pans, pans, 0, 0, 0);
    }
}
