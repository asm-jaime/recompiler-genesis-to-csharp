using GenesisRecompiler.Decoding;

namespace GenesisRecompiler.Tests;

public sealed class ProgramMemory(uint origin, params ushort[] words) : IInstructionMemory
{
    public ushort ReadWord(uint address)
    {
        var index = (int)(address - origin) / 2;
        if (index < 0 || index >= words.Length)
        {
            return 0;
        }

        return words[index];
    }
}
