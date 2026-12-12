namespace GenesisRecompiler.Runtime.Hardware;

public readonly record struct FmTimerState(int TimerA, int TimerB, int PeriodA, int PeriodB,
    int CounterA, int CounterB, byte Mode, byte Status, long BusyUntil);

public readonly record struct FmTimerCheckpoint(FmTimerState State, long NextSampleClock, long FrameStart, ushort Address);

public sealed class FmTimers
{
    private FmTimerState state;
    private ushort address;
    private long frameEnd;

    public FmTimers(FmTimerState initial, long nextSampleClock, long frameStart, ushort initialAddress)
    {
        if ((initial.Mode & 0xc0) != 0)
        {
            throw new NotSupportedException("CSM and three-slot modes require original channel evidence.")
            {
                HelpLink = "unreachable: U5301 (coverage-refusal-owners)"
            };
        }
        state = initial;
        NextSampleClock = nextSampleClock;
        frameEnd = frameStart + 896040;
        address = initialAddress;
    }

    public FmTimerState State => state;
    public long NextSampleClock { get; private set; }

    public FmTimers(FmTimerCheckpoint checkpoint)
        : this(checkpoint.State, checkpoint.NextSampleClock, checkpoint.FrameStart, checkpoint.Address)
    {
    }

    public FmTimerCheckpoint CaptureState() => new(state, NextSampleClock, frameEnd - 896040, address);

    public void AdvanceTo(long masterClock)
    {
        AdvanceFrames(masterClock);
        AdvanceBatch(masterClock);
    }

    public byte ReadStatus(long masterClock, int port)
    {
        AdvanceFrames(masterClock);
        if (port != 0)
        {
            return 0;
        }
        AdvanceBatch(masterClock);
        return (byte)(state.Status | ((masterClock < state.BusyUntil) switch
        {
            true => 128,
            _ => 0
        }));
    }

    public void Write(long masterClock, int port, byte value)
    {
        if (port is < 0 or > 3)
        {
            throw new ArgumentOutOfRangeException(nameof(port));
        }
        AdvanceFrames(masterClock);
        if ((port & 1) == 0)
        {
            address = (ushort)(value | (port switch
            {
                2 => 256,
                _ => 0
            }));
            return;
        }
        SetRegister(masterClock, address, value);
    }

    internal void SetRegister(long masterClock, ushort register, byte value)
    {
        address = register;
        AdvanceFrames(masterClock);
        AdvanceBatch(masterClock);
        var frameStart = frameEnd - 896040;
        var local = masterClock - frameStart;
        state = state with { BusyUntil = frameStart + (((local + 41) / 42) + 32) * 42 };
        switch (address)
        {
            case 0x24:
                var high = (state.TimerA & 3) | (value << 2);
                state = state with { TimerA = high, PeriodA = 1024 - high };
                break;
            case 0x25:
                var low = (state.TimerA & 0x3fc) | (value & 3);
                state = state with { TimerA = low, PeriodA = 1024 - low };
                break;
            case 0x26:
                state = state with { TimerB = value, PeriodB = (256 - value) << 4 };
                break;
            case 0x27:
                if ((value & 0xc0) != 0)
                {
                    throw new NotSupportedException("CSM and three-slot modes require original channel evidence.")
                    {
                        HelpLink = "unreachable: U5302 (coverage-refusal-owners)"
                    };
                }
                state = state with
                {
                    CounterA = ((value & 1) != 0 && (state.Mode & 1) == 0) switch
                    {
                        true => state.PeriodA,
                        _ => state.CounterA
                    },
                    CounterB = ((value & 2) != 0 && (state.Mode & 2) == 0) switch
                    {
                        true => state.PeriodB,
                        _ => state.CounterB
                    },
                    Status = (byte)(state.Status & ~(value >> 4)), Mode = value
                };
                break;
        }
    }

    private void AdvanceFrames(long masterClock)
    {
        while (masterClock >= frameEnd)
        {
            AdvanceBatch(frameEnd);
            state = state with { BusyUntil = Math.Max(frameEnd, state.BusyUntil) };
            frameEnd += 896040;
        }
    }

    private void AdvanceBatch(long masterClock)
    {
        if (masterClock <= NextSampleClock)
        {
            return;
        }
        var samples = checked((int)((masterClock - NextSampleClock + 1007) / 1008));
        var counterA = state.CounterA;
        var counterB = state.CounterB;
        var status = state.Status;
        if ((state.Mode & 1) != 0)
        {
            for (var sample = 0; sample < samples; sample++)
            {
                if (--counterA <= 0)
                {
                    if ((state.Mode & 4) != 0)
                    {
                        status |= 1;
                    }
                    counterA = state.PeriodA;
                }
            }
        }
        if ((state.Mode & 2) != 0)
        {
            counterB -= samples;
            if (counterB <= 0)
            {
                if ((state.Mode & 8) != 0)
                {
                    status |= 2;
                }
                do { counterB += state.PeriodB; } while (counterB <= 0);
            }
        }
        state = state with { CounterA = counterA, CounterB = counterB, Status = status };
        NextSampleClock += samples * 1008L;
    }
}
