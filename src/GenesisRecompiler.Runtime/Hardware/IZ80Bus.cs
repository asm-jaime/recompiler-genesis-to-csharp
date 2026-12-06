namespace GenesisRecompiler.Runtime.Hardware;

public interface IZ80Bus
{
    byte ReadMemory(ushort address);
    void WriteMemory(ushort address, byte value);
    byte ReadPort(ushort address);
    void WritePort(ushort address, byte value);
    byte AcknowledgeInterrupt();
    void ReturnFromInterrupt();
}
