using GenesisRecompiler.Runtime.Video;

namespace GenesisRecompiler.Tests.Programs;

public sealed class RecordingVideoMemory(VideoMemory memory) : IVideoMemory
{
    public List<string> Writes { get; } = [];

    public void BeginUpload(VideoUpload upload)
    {
        memory.BeginUpload(upload);
    }

    public void CopyVram(int destination, int source)
    {
        Writes.Add($"VRAM {destination:X4}={memory.ReadVram(source):X2}");
        memory.CopyVram(destination, source);
    }

    public void WriteVram(int address, byte value)
    {
        Writes.Add($"VRAM {address:X4}={value:X2}");
        memory.WriteVram(address, value);
    }

    public void WriteMode4Vram(int address, byte value)
    {
        Writes.Add($"Mode 4 VRAM {address:X4}={value:X2}");
        memory.WriteMode4Vram(address, value);
    }

    public byte ReadVram(int address)
    {
        return memory.ReadVram(address);
    }

    public void WriteCram(int address, ushort packed)
    {
        Writes.Add($"CRAM {address:X2}={packed:X3}");
        memory.WriteCram(address, packed);
    }

    public ushort ReadCram(int address)
    {
        return memory.ReadCram(address);
    }

    public void WriteVsram(int address, ushort value)
    {
        Writes.Add($"VSRAM {address:X2}={value:X3}");
        memory.WriteVsram(address, value);
    }

    public ushort ReadVsram(int address)
    {
        return memory.ReadVsram(address);
    }

    public void WriteRegister(int register, byte value)
    {
        Writes.Add($"register {register}={value:X2}");
        memory.WriteRegister(register, value);
    }

    public byte ReadRegister(int register)
    {
        return memory.ReadRegister(register);
    }
}
