namespace GenesisRecompiler.Runtime.Hardware;

public sealed record GenesisPortWrite(string Device, uint Address, int Width, ushort Value);
