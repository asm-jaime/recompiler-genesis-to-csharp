namespace GenesisRecompiler.Runtime.Video;

public abstract class VideoTable
{
    protected VideoTable(VideoMemory memory)
    {
        Memory = memory;
        Registers = memory.Registers;
    }

    protected VideoMemory Memory { get; }
    protected VideoRegisters Registers { get; }

    protected int ReadWord(byte[] store, int address)
    {
        return (store[address & (store.Length - 1)] << 8) | store[(address + 1) & (store.Length - 1)];
    }
}
