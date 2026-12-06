namespace GenesisRecompiler.Runtime.Hardware;

public enum M68000AccessKind
{
    Read,
    Write,
    InstructionFetch,
    ReadModifyWrite,
}
