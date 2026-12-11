namespace GenesisRecompiler.Comparator.Emulator;

public sealed record GenesisPortWrite(string Device, uint Address, int Width, ushort Value);
