namespace GenesisRecompiler.Runtime;

public interface IRecompiledProgram
{
    void Call(uint target);

    void Run(uint address, uint stopAt);
}
