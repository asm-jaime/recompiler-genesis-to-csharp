namespace GenesisRecompiler.Runtime.Hardware;

public sealed class SoundWriteCounts
{
    private const int DacRegister = 0x2A;
    private int firstPartAddress;

    public long Typed { get; internal set; }
    public long MainFm { get; private set; }
    public long SoundFm { get; private set; }
    public long MainDac { get; private set; }
    public long SoundDac { get; private set; }
    public long MainPsg { get; private set; }
    public long SoundPsg { get; private set; }
    public long MainZ80Ram { get; private set; }

    public void Fm(int port, byte value, bool fromSoundProcessor)
    {
        var dac = port == 1 && firstPartAddress == DacRegister;
        if (port == 0)
        {
            firstPartAddress = value;
        }

        if (fromSoundProcessor)
        {
            SoundFm++;
            if (dac)
            {
                SoundDac++;
            }

            return;
        }

        MainFm++;
        if (dac)
        {
            MainDac++;
        }
    }

    public void Psg(bool fromSoundProcessor)
    {
        if (fromSoundProcessor)
        {
            SoundPsg++;
            return;
        }

        MainPsg++;
    }

    public void Z80Ram()
    {
        MainZ80Ram++;
    }

    public string Report()
    {
        return $"sound chips: FM {MainFm + SoundFm} port writes ({MainFm} from the 68000, {SoundFm} from the Z80), "
            + $"DAC samples {MainDac} from the 68000 and {SoundDac} from the Z80, "
            + $"PSG {MainPsg + SoundPsg} writes ({MainPsg} from the 68000, {SoundPsg} from the Z80), "
            + $"{MainZ80Ram} bytes of Z80 RAM written by the 68000";
    }
}
