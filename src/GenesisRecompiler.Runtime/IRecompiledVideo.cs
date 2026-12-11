using GenesisRecompiler.Runtime.Video;

namespace GenesisRecompiler.Runtime;

public interface IRecompiledVideo
{
    void SetVideoRegister(VideoRegister register, byte value);

    void SetVideoAddress(VideoAccess access, int address);

    void WriteVideoData(RecompiledSize size, uint value);
}
