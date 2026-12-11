namespace GenesisRecompiler.Runtime.Video;

public sealed class CountingVideoPorts(IVideoPorts ports, IVideoTiming timing, VideoClock clock) : IVideoPorts, IVideoTiming
{
    public long StatusReads { get; private set; }
    public long CounterReads { get; private set; }
    public long DataReads { get; private set; }
    public long DataWrites { get; private set; }
    public long ControlWrites { get; private set; }
    public long ActiveDisplayWrites { get; private set; }
    public long ProcessorWaits { get; private set; }
    public long ProcessorWaitCycles { get; private set; }
    public long MainBusWaits { get; private set; }
    public long MainBusWaitCycles { get; private set; }

    public bool MainBusDmaActive => timing.MainBusDmaActive;
    public long MainBusDmaEnd => timing.MainBusDmaEnd;

    public void WriteData(ushort value)
    {
        DataWrites++;
        CountActiveDisplayWrite();
        ports.WriteData(value);
    }

    public void WriteControl(ushort value)
    {
        ControlWrites++;
        CountActiveDisplayWrite();
        ports.WriteControl(value);
    }

    public ushort ReadData()
    {
        DataReads++;
        return ports.ReadData();
    }

    public ushort ReadStatus(int readDelay)
    {
        StatusReads++;
        return ports.ReadStatus(readDelay);
    }

    public ushort ReadCounter()
    {
        CounterReads++;
        return ports.ReadCounter();
    }

    public long WaitForProcessor(long cycles)
    {
        var until = timing.WaitForProcessor(cycles);
        if (until > cycles)
        {
            ProcessorWaits++;
            ProcessorWaitCycles += until - cycles;
        }
        return until;
    }

    public long WaitForMainBus(long cycles)
    {
        var until = timing.WaitForMainBus(cycles);
        if (until > cycles)
        {
            MainBusWaits++;
            MainBusWaitCycles += until - cycles;
        }
        return until;
    }

    public string Report()
    {
        return $"video ports: {StatusReads} status reads, {CounterReads} counter reads, {DataReads} data reads, "
            + $"{DataWrites} data writes, {ControlWrites} control writes, {ActiveDisplayWrites} writes during active display, "
            + $"{ProcessorWaits} processor waits ({ProcessorWaitCycles} cycles), {MainBusWaits} sound bus waits ({MainBusWaitCycles} cycles)";
    }

    private void CountActiveDisplayWrite()
    {
        if (clock.Line < clock.ActiveHeight)
        {
            ActiveDisplayWrites++;
        }
    }
}
