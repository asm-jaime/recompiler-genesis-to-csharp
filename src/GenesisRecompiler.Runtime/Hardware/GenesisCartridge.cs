namespace GenesisRecompiler.Runtime.Hardware;

public sealed class GenesisCartridge(byte[] rom)
{
    internal byte[] Bytes { get; } = rom.ToArray();
}
