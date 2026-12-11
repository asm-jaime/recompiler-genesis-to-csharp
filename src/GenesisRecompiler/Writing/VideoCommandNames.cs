namespace GenesisRecompiler.Writing;

public sealed class VideoCommandNames
{
    private const uint ControlPort = 0xC00004;
    private const uint ControlMirror = 0xC00006;
    private const int RegisterCount = 24;

    private readonly string[] registers =
    [
        "ModeSet1", "ModeSet2", "PlaneATable", "WindowTable", "PlaneBTable", "SpriteTable", "SpritePatternBase", "Backdrop",
        "Mode4HorizontalScroll", "Mode4VerticalScroll", "HorizontalInterruptCounter", "ModeSet3", "ModeSet4",
        "HorizontalScrollTable", "PlanePatternBase", "AutoIncrement", "PlaneSize", "WindowColumn", "WindowRow",
        "DmaLengthLow", "DmaLengthHigh", "DmaSourceLow", "DmaSourceMiddle", "DmaSourceHigh"
    ];

    private readonly Dictionary<uint, string> accesses = new()
    {
        [0x00] = "VramRead",
        [0x01] = "VramWrite",
        [0x03] = "CramWrite",
        [0x04] = "VsramRead",
        [0x05] = "VsramWrite",
        [0x08] = "CramRead",
        [0x0C] = "VramByteRead",
        [0x21] = "VramDma",
        [0x23] = "CramDma",
        [0x25] = "VsramDma",
        [0x30] = "VramCopy"
    };

    public bool IsControlPort(uint address)
    {
        return address is ControlPort or ControlMirror;
    }

    public string? RegisterWrite(uint value)
    {
        var word = value & 0xFFFF;
        var register = (int)(word >> 8) & 0x1F;
        if ((word & 0xE000) != 0x8000 || register >= RegisterCount)
        {
            return null;
        }

        return $"SetVideoRegister(VideoRegister.{registers[register]}, 0x{word & 0xFF:X2}";
    }

    public string? AddressCommand(uint value)
    {
        var high = value >> 16;
        var low = value & 0xFFFF;
        if ((high & 0xC000) == 0x8000 || (low & 0xFF0C) != 0)
        {
            return null;
        }

        var code = (high >> 14) | (((low >> 4) & 0xF) << 2);
        if (accesses.TryGetValue(code, out var access) is false)
        {
            return null;
        }

        var address = (high & 0x3FFF) | ((low & 3) << 14);
        return $"SetVideoAddress(VideoAccess.{access}, 0x{address:X4}";
    }
}
