namespace GenesisRecompiler.Runtime.Video;

public sealed class CountingVideoPorts(IVideoPorts ports, VideoClock clock) : IVideoPorts
{
    public long StatusReads { get; private set; }
    public long CounterReads { get; private set; }
    public long DataReads { get; private set; }
    public long DataWrites { get; private set; }
    public long ControlWrites { get; private set; }
    public long ActiveDisplayWrites { get; private set; }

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

    public void SetRegister(VideoRegister register, byte value)
    {
        ControlWrites++;
        CountActiveDisplayWrite();
        ports.SetRegister(register, value);
    }

    public void SetAddress(VideoAccess access, int address)
    {
        ControlWrites += 2;
        CountActiveDisplayWrite();
        CountActiveDisplayWrite();
        ports.SetAddress(access, address);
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

    public string Report()
    {
        return $"video ports: {StatusReads} status reads, {CounterReads} counter reads, {DataReads} data reads, "
            + $"{DataWrites} data writes, {ControlWrites} control writes, {ActiveDisplayWrites} writes during active display";
    }

    private void CountActiveDisplayWrite()
    {
        if (clock.Line < clock.ActiveHeight)
        {
            ActiveDisplayWrites++;
        }
    }
}
