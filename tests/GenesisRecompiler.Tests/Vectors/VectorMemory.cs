using GenesisRecompiler.Decoding;

namespace GenesisRecompiler.Tests.Vectors;

public sealed class VectorMemory(VectorState state) : IInstructionMemory
{
    private readonly Dictionary<uint, ushort> words = state.Ram.ToDictionary(entry => entry.Key, entry => entry.Value);

    public uint InstructionAddress => state.Registers[18] - 4;

    public ushort ReadWord(uint address)
    {
        return words.GetValueOrDefault(address & 0xFFFFFF);
    }
}
