using GenesisRecompiler.Decoding;

namespace GenesisRecompiler.Discovery;

public sealed class RomImage(byte[] bytes) : IInstructionMemory
{
    public const uint AddressMask = 0x00FFFFFF;
    public const uint CodeStart = 0x200;
    public const uint WorkRamStart = 0xE00000;

    public uint Length => (uint)bytes.Length;

    public bool Contains(uint address, int length)
    {
        return (ulong)address + (ulong)length <= Length;
    }

    public bool IsCodeAddress(uint address)
    {
        return (address & 1) == 0 && address >= CodeStart && Contains(address, 2);
    }

    public bool IsCallableAddress(uint address)
    {
        return IsCodeAddress(address) || ((address & 1) == 0 && address >= WorkRamStart && address <= AddressMask);
    }

    public ushort ReadWord(uint address)
    {
        if (Contains(address, 2) is false)
        {
            return 0;
        }

        return (ushort)((bytes[address] << 8) | bytes[address + 1]);
    }

    public uint ReadLong(uint address)
    {
        return ((uint)ReadWord(address) << 16) | ReadWord(address + 2);
    }
}
