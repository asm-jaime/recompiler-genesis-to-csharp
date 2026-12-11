namespace GenesisRecompiler.Runtime.Video;

public interface IVideoPorts
{
    void WriteData(ushort value);
    void WriteControl(ushort value);
    ushort ReadData();
    ushort ReadStatus(int readDelay);
    ushort ReadCounter();
}
