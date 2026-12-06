namespace GenesisRecompiler.Host;

public sealed class PngChecksum
{
    private const uint Polynomial = 0xEDB88320;
    private const uint AllBits = 0xFFFFFFFF;

    private readonly uint[] table = new uint[256];

    public PngChecksum()
    {
        for (var index = 0u; index < table.Length; index++)
        {
            var value = index;
            for (var bit = 0; bit < 8; bit++)
            {
                if ((value & 1) != 0)
                {
                    value = Polynomial ^ (value >> 1);
                }
                else
                {
                    value >>= 1;
                }
            }

            table[index] = value;
        }
    }

    public uint Compute(byte[] first, byte[] second)
    {
        var crc = AllBits;
        crc = Append(crc, first);
        crc = Append(crc, second);
        return crc ^ AllBits;
    }

    private uint Append(uint crc, byte[] bytes)
    {
        foreach (var value in bytes)
        {
            crc = table[(crc ^ value) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }
}
