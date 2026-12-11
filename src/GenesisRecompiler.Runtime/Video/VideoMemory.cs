namespace GenesisRecompiler.Runtime.Video;

public sealed class VideoMemory : IVideoMemory
{
    private const int PowerOnHorizontalInterruptCounter = 0xFF;
    private readonly byte[] registerFile = new byte[24];

    public VideoMemory()
    {
        registerFile[10] = PowerOnHorizontalInterruptCounter;
        Registers = new VideoRegisters(registerFile);
    }

    internal byte[] Vram { get; } = new byte[65536];
    internal byte[] Cram { get; } = new byte[128];
    internal byte[] Vsram { get; } = new byte[128];
    internal byte[] SpriteCache { get; } = new byte[1024];
    public VideoRegisters Registers { get; }
    public Action<int, byte>? RegisterWriting { get; set; }
    public Action<int, byte>? RegisterWritten { get; set; }
    public Action<int, ushort>? ColorWriting { get; set; }

    public void BeginUpload(VideoUpload upload)
    {
    }

    public void CopyVram(int destination, int source)
    {
        WriteVram(destination, Vram[source]);
    }

    public void WriteVram(int address, byte value)
    {
        Vram[address] = value;
        var table = Registers.SpriteTable;
        var size = Registers.SpriteTableSize;
        if ((address & ~(size - 1) & 0xFFFF) == table)
        {
            SpriteCache[address & (size - 1)] = value;
        }
    }

    public void WriteMode4Vram(int address, byte value)
    {
        Vram[address] = value;
    }

    public byte ReadVram(int address)
    {
        return Vram[address];
    }

    public void WriteCram(int address, ushort packed)
    {
        ColorWriting?.Invoke(address, packed);
        StoreWord(Cram, address, packed);
    }

    public ushort ReadCram(int address)
    {
        return ReadWord(Cram, address);
    }

    public void WriteVsram(int address, ushort value)
    {
        StoreWord(Vsram, address, value);
    }

    public ushort ReadVsram(int address)
    {
        return ReadWord(Vsram, address);
    }

    public void WriteRegister(int register, byte value)
    {
        RegisterWriting?.Invoke(register, value);
        var previous = registerFile[register];
        registerFile[register] = value;
        RegisterWritten?.Invoke(register, previous);
    }

    public byte ReadRegister(int register)
    {
        return registerFile[register];
    }

    private ushort ReadWord(byte[] memory, int offset)
    {
        return (ushort)((memory[offset] << 8) | memory[offset + 1]);
    }

    private void StoreWord(byte[] memory, int offset, ushort value)
    {
        memory[offset] = (byte)(value >> 8);
        memory[offset + 1] = (byte)value;
    }
}
