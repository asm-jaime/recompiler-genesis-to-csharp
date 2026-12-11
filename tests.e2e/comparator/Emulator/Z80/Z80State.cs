namespace GenesisRecompiler.Comparator.Emulator.Z80;

public sealed class Z80State
{
    public byte Accumulator { get; set; }
    public byte Flags { get; set; }
    public byte RegisterB { get; set; }
    public byte RegisterC { get; set; }
    public byte RegisterD { get; set; }
    public byte RegisterE { get; set; }
    public byte RegisterH { get; set; }
    public byte RegisterL { get; set; }
    public byte InterruptVector { get; set; }
    public byte Refresh { get; set; }
    public ushort ProgramCounter { get; set; }
    public ushort StackPointer { get; set; }
    public ushort IndexX { get; set; }
    public ushort IndexY { get; set; }
    public ushort AlternateAf { get; set; }
    public ushort AlternateBc { get; set; }
    public ushort AlternateDe { get; set; }
    public ushort AlternateHl { get; set; }
    public ushort Memptr { get; set; }
    public bool Iff1 { get; set; }
    public bool Iff2 { get; set; }
    public byte InterruptMode { get; set; }
    public bool EiDelay { get; set; }
    public byte FlagLatch { get; set; }
    public bool InterruptParityPending { get; set; }
    public bool Halted { get; set; }

    public ushort AccumulatorFlags
    {
        get => (ushort)((Accumulator << 8) | Flags);
        set
        {
            Accumulator = (byte)(value >> 8);
            Flags = (byte)value;
        }
    }

    public ushort RegisterBc
    {
        get => (ushort)((RegisterB << 8) | RegisterC);
        set
        {
            RegisterB = (byte)(value >> 8);
            RegisterC = (byte)value;
        }
    }

    public ushort RegisterDe
    {
        get => (ushort)((RegisterD << 8) | RegisterE);
        set
        {
            RegisterD = (byte)(value >> 8);
            RegisterE = (byte)value;
        }
    }

    public ushort RegisterHl
    {
        get => (ushort)((RegisterH << 8) | RegisterL);
        set
        {
            RegisterH = (byte)(value >> 8);
            RegisterL = (byte)value;
        }
    }
}
