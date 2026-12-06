namespace GenesisRecompiler.Runtime;

public sealed class RecompiledReturnElsewhere(uint address, uint expected)
    : Exception($"Recompiled callee returned to {address:X6}, not {expected:X6}")
{
    public uint Address => address;
}
