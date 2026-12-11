namespace GenesisRecompiler.Comparator.Emulator;

public sealed class GenesisCartridge(byte[] rom)
{
    internal byte[] Bytes { get; } = rom.ToArray();
}
