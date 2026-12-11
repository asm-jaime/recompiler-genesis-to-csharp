namespace GenesisRecompiler.Comparator.Emulator;

public sealed class GenesisYm2612
{
    private int selectedRegister;
    private int timerA;
    private int timerB;
    private int mode;
    private int status;
    private long sampleClock;
    private long busyUntil;

    private long sampleOrigin;

    public byte[] Registers { get; } = new byte[512];

    public void Write(int port, byte value, long masterCycles)
    {
        if ((port & 1) == 0)
        {
            selectedRegister = ((port & 2) << 7) | value;
            return;
        }
        Advance(masterCycles);
        busyUntil = ((masterCycles + 6) / 7 + 32) * 7;
        if ((selectedRegister & 0x100) != ((port & 2) << 7))
        {
            return;
        }
        Registers[selectedRegister] = value;
        if (selectedRegister == 0x27)
        {
            if ((value & 1) != 0 && (mode & 1) == 0)
            {
                timerA = TimerAPeriod();
            }
            if ((value & 2) != 0 && (mode & 2) == 0)
            {
                timerB = TimerBPeriod();
            }
            status &= ~(value >> 4);
            mode = value;
        }
    }

    public byte ReadStatus(int port, long masterCycles)
    {
        if (port != 0)
        {
            return 0;
        }
        Advance(masterCycles);
        var result = status;
        if (masterCycles < busyUntil)
        {
            result |= 0x80;
        }
        return (byte)result;
    }

    public void Reset(long masterCycles)
    {
        Advance(masterCycles);
        Array.Clear(Registers);
        selectedRegister = 0;
        timerA = 0;
        timerB = 0;
        mode = 0;
        status = 0;
        busyUntil = 0;
    }

    private void Advance(long masterCycles)
    {
        var nextSample = (masterCycles - sampleOrigin + 1007) / 1008;
        var elapsed = (int)(nextSample - sampleClock);
        if (elapsed <= 0)
        {
            return;
        }
        sampleClock = nextSample;
        if ((mode & 1) != 0)
        {
            timerA -= elapsed;
            if (timerA <= 0)
            {
                if ((mode & 4) != 0)
                {
                    status |= 1;
                }
                var period = TimerAPeriod();
                timerA += ((-timerA / period) + 1) * period;
            }
        }
        if ((mode & 2) != 0)
        {
            timerB -= elapsed;
            if (timerB <= 0)
            {
                if ((mode & 8) != 0)
                {
                    status |= 2;
                }
                var period = TimerBPeriod();
                timerB += ((-timerB / period) + 1) * period;
            }
        }
    }

    private int TimerAPeriod() => 1024 - ((Registers[0x24] << 2) | (Registers[0x25] & 3));
    private int TimerBPeriod() => (256 - Registers[0x26]) * 16;
}
