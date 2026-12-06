namespace GenesisRecompiler.Runtime.Hardware;

[Flags]
public enum GenesisButtons : byte
{
    None = 0,
    Up = 1,
    Down = 2,
    Left = 4,
    Right = 8,
    B = 16,
    C = 32,
    A = 64,
    Start = 128
}
