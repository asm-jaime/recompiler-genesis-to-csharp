namespace GenesisRecompiler.Runtime.Video;

public interface IVideoPorts
{
    void WriteData(ushort value);
    void WriteControl(ushort value);
    void SetRegister(VideoRegister register, byte value);
    void SetAddress(VideoAccess access, int address);
    ushort ReadData();
    ushort ReadStatus(int readDelay);
    ushort ReadCounter();
}
