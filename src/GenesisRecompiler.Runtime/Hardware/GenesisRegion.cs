namespace GenesisRecompiler.Runtime.Hardware;

public sealed record GenesisRegion(bool Overseas, bool Pal)
{
    private const byte OverseasBit = 0x80;
    private const byte PalBit = 0x40;
    private const byte NoExpansionUnitBit = 0x20;
    private const int NtscLines = 262;
    private const int PalLines = 313;
    private const uint NtscMasterClock = 53693175;
    private const uint PalMasterClock = 53203424;

    public byte VersionRegister
    {
        get
        {
            var version = NoExpansionUnitBit;
            if (Overseas)
            {
                version |= OverseasBit;
            }

            if (Pal)
            {
                version |= PalBit;
            }

            return version;
        }
    }

    public int LinesPerFrame
    {
        get
        {
            if (Pal)
            {
                return PalLines;
            }

            return NtscLines;
        }
    }

    public uint MasterClock
    {
        get
        {
            if (Pal)
            {
                return PalMasterClock;
            }

            return NtscMasterClock;
        }
    }
}
