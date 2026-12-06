using GenesisRecompiler.Decoding;

namespace GenesisRecompiler.Discovery;

public sealed class StaticOperands
{
    public uint? Address(Operand? operand)
    {
        return operand switch
        {
            { Mode: AddressingMode.AbsoluteShort or AddressingMode.AbsoluteLong or AddressingMode.ProgramDisplacement } => operand.Value & RomImage.AddressMask,
            _ => null
        };
    }
}
