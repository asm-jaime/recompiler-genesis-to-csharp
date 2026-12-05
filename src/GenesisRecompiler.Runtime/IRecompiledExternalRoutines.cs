namespace GenesisRecompiler.Runtime;

public interface IRecompiledExternalRoutines
{
    void Call(RecompiledMachine machine, uint target);
}
