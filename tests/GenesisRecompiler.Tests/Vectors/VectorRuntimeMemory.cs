using GenesisRecompiler.Runtime;

namespace GenesisRecompiler.Tests.Vectors;

public sealed class VectorRuntimeMemory : IRecompiledMemory
{
    private readonly byte[] memory = new byte[0x1000000];

    public VectorRuntimeMemory(VectorState state)
    {
        foreach (var entry in state.Ram)
        {
            memory[entry.Key] = (byte)(entry.Value >> 8);
            memory[entry.Key | 1] = (byte)entry.Value;
        }
    }

    public ushort PeekWord(uint address)
    {
        return (ushort)((memory[address & 0xFFFFFF] << 8) | memory[(address + 1) & 0xFFFFFF]);
    }

    public uint Read(RecompiledMachine machine, uint address, RecompiledSize size)
    {
        RequireAligned(address, size);
        uint value = 0;
        for (var index = 0; index < (int)size; index++)
        {
            value = (value << 8) | memory[(address + (uint)index) & 0xFFFFFF];
        }

        return value;
    }

    public void Write(RecompiledMachine machine, uint address, RecompiledSize size, uint value)
    {
        RequireAligned(address, size);
        for (var index = 0; index < (int)size; index++)
        {
            memory[(address + (uint)index) & 0xFFFFFF] = (byte)(value >> (((int)size - index - 1) * 8));
        }
    }

    private void RequireAligned(uint address, RecompiledSize size)
    {
        if (size != RecompiledSize.Byte && (address & 1) != 0)
        {
            throw new RecompiledAddressError($"odd address {address:X6}");
        }
    }
}
