namespace GenesisRecompiler.Runtime;

public sealed class GenesisMemory(byte[] rom, byte[] ram, IRecompiledDevices? devices = null) : IRecompiledMemory
{
    private const uint RamStart = 0xE00000;

    public uint Read(RecompiledMachine machine, uint address, RecompiledSize size)
    {
        if (devices is not null && address >= rom.Length && address < RamStart)
        {
            return devices.Read(machine, address, size);
        }

        RequireAligned(address, size, "read");
        uint value = 0;
        for (var index = 0; index < (int)size; index++)
        {
            value = (value << 8) | ReadByte((address + (uint)index) & 0xFFFFFF);
        }

        return value;
    }

    public void Write(RecompiledMachine machine, uint address, RecompiledSize size, uint value)
    {
        if (devices is not null && address >= rom.Length && address < RamStart)
        {
            devices.Write(machine, address, size, value);
            return;
        }

        RequireAligned(address, size, "write");
        for (var index = 0; index < (int)size; index++)
        {
            WriteByte((address + (uint)index) & 0xFFFFFF, (byte)(value >> (((int)size - index - 1) * 8)));
        }
    }

    private void RequireAligned(uint address, RecompiledSize size, string access)
    {
        if (size != RecompiledSize.Byte && (address & 1) != 0)
        {
            throw new RecompiledAddressError($"{size} {access} at odd address {address:X6} raises an address error");
        }
    }

    private byte ReadByte(uint address)
    {
        if (address < rom.Length)
        {
            return rom[address];
        }

        if (address >= RamStart)
        {
            return ram[address & 0xFFFF];
        }

        throw new NotSupportedException($"Read at {address:X6} is outside ROM and RAM");
    }

    private void WriteByte(uint address, byte value)
    {
        if (address >= RamStart)
        {
            ram[address & 0xFFFF] = value;
            return;
        }

        throw new NotSupportedException($"Write at {address:X6} is outside RAM");
    }
}
