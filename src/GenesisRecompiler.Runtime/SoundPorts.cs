namespace GenesisRecompiler.Runtime;

public sealed class SoundPorts
{
    public const uint FmAddress = 0xA04000;
    public const uint FmData = 0xA04001;
    public const uint FmSecondAddress = 0xA04002;
    public const uint FmSecondData = 0xA04003;
    public const uint Psg = Video.VideoPorts.Psg;
}

public interface IRecompiledSound
{
    void WriteFm(int port, byte value);
    void WritePsg(byte value);
}
