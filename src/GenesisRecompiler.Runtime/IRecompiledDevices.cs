namespace GenesisRecompiler.Runtime;

public interface IRecompiledDevices
{
    void Instruction(RecompiledMachine machine, uint address);

    uint Read(RecompiledMachine machine, uint address, RecompiledSize size);

    void Write(RecompiledMachine machine, uint address, RecompiledSize size, uint value);
}
