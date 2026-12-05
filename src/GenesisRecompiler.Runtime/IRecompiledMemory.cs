namespace GenesisRecompiler.Runtime;

public interface IRecompiledMemory
{
    uint Read(RecompiledMachine machine, uint address, RecompiledSize size);

    void Write(RecompiledMachine machine, uint address, RecompiledSize size, uint value);
}
