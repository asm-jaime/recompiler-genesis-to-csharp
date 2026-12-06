namespace GenesisRecompiler.Runtime.Hardware;

public sealed class GenesisRegionReader
{
    private const int RegionField = 0x1F0;
    private const int RegionLength = 3;
    private const int JapanBit = 1;
    private const int AmericasBit = 4;
    private const int EuropeBit = 8;

    public GenesisRegion Read(byte[] rom)
    {
        var regions = 0;
        for (var offset = RegionField; offset < RegionField + RegionLength && offset < rom.Length; offset++)
        {
            regions |= Regions((char)rom[offset]);
        }

        if ((regions & AmericasBit) != 0 || regions == 0)
        {
            return new GenesisRegion(true, false);
        }

        if ((regions & EuropeBit) != 0)
        {
            return new GenesisRegion(true, true);
        }

        return new GenesisRegion(false, false);
    }

    private int Regions(char code)
    {
        return code switch
        {
            'J' => JapanBit,
            'U' => AmericasBit,
            'E' => EuropeBit,
            >= '0' and <= '9' => code - '0',
            >= 'A' and <= 'F' => code - 'A' + 10,
            _ => 0
        };
    }
}
