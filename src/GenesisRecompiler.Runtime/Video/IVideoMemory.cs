namespace GenesisRecompiler.Runtime.Video;

public interface IVideoMemory
{
    void BeginUpload(VideoUpload upload);
    void WriteVram(int address, byte value);
    void CopyVram(int destination, int source);
    void WriteMode4Vram(int address, byte value);
    byte ReadVram(int address);
    void WriteCram(int address, ushort packed);
    ushort ReadCram(int address);
    void WriteVsram(int address, ushort value);
    ushort ReadVsram(int address);
    void WriteRegister(int register, byte value);
    byte ReadRegister(int register);
}
