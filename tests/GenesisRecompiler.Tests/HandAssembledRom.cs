namespace GenesisRecompiler.Tests;

public sealed class HandAssembledRom(int size)
{
    private readonly byte[] bytes = new byte[size];

    public byte[] Bytes => bytes;

    public HandAssembledRom Long(uint address, uint value)
    {
        return Words(address, (ushort)(value >> 16), (ushort)value);
    }

    public HandAssembledRom Words(uint address, params ushort[] words)
    {
        foreach (var word in words)
        {
            bytes[address] = (byte)(word >> 8);
            bytes[address + 1] = (byte)word;
            address += 2;
        }

        return this;
    }
}
