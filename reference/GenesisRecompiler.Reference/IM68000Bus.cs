namespace GenesisRecompiler.Reference;

public enum M68000AccessKind { Read, Write, InstructionFetch, ReadModifyWrite }

public interface IM68000Bus
{
    byte ReadByte(uint address, M68000AccessKind kind, bool supervisor);
    ushort ReadWord(uint address, M68000AccessKind kind, bool supervisor);
    void WriteByte(uint address, byte value, M68000AccessKind kind, bool supervisor);
    void WriteWord(uint address, ushort value, M68000AccessKind kind, bool supervisor);
    void ResetDevices();
    void AcknowledgeInterrupt(int level);
}
