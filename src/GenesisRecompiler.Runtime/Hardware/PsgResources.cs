namespace GenesisRecompiler.Runtime.Hardware;

internal sealed class PsgResources(SoundResources resources, uint masterClock, Action<PsgDelta> output)
{
    private readonly Channel[] channels = Enumerable.Range(0, 4)
        .Select(index => new Channel(index, new SoundResources.Voice(resources, masterClock), output)).ToArray();

    public void Write(long clock, int index, PsgChannelState state)
    {
        var channel = channels[index];
        var name = state.Amplitude switch
        {
            0 => null,
            _ => $"psg{index + 1}-{state.Register:D3}-{state.Amplitude}"
        };
        channel.Change(clock, name);
    }

    public void Delta(PsgDelta delta) => channels[delta.Channel].Delta(delta);

    public void Finish(long end)
    {
        foreach (var channel in channels)
        {
            channel.AdvanceTo(end);
        }
    }

    private sealed class Channel(int index, SoundResources.Voice voice, Action<PsgDelta> output)
    {
        private long nextSample;
        private int original;
        private int audible;

        public void Change(long clock, string? name)
        {
            if (name == voice.Name)
            {
                return;
            }

            AdvanceTo(clock);
            voice.Start(name, clock);
            nextSample = clock;
            if (voice.Replaced is false)
            {
                Emit(clock, original);
            }
        }

        public void Delta(PsgDelta delta)
        {
            AdvanceTo(delta.Clock);
            original += delta.Left;
            if (voice.Replaced is false)
            {
                audible = original;
                output(delta);
            }
        }

        public void AdvanceTo(long clock)
        {
            if (voice.Name is null)
            {
                return;
            }
            while (nextSample < clock)
            {
                var value = voice.Sample(nextSample, original);
                if (voice.Replaced)
                {
                    Emit(nextSample, value);
                }
                nextSample += SoundResources.Voice.SampleClocks;
            }
        }

        private void Emit(long clock, int value)
        {
            var difference = value - audible;
            if (difference != 0)
            {
                output(new PsgDelta(clock, index, difference, difference));
                audible = value;
            }
        }
    }
}
