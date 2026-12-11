namespace GenesisRecompiler.Writing;

public sealed class VideoPortNames
{
    private const string Type = "VideoPorts";
    private readonly Dictionary<uint, string> names = new()
    {
        [0xC00000] = "Data",
        [0xC00002] = "DataMirror",
        [0xC00004] = "Control",
        [0xC00006] = "ControlMirror",
        [0xC00008] = "Counter",
        [0xC0000A] = "CounterMirror",
        [0xC0000C] = "CounterSecondMirror",
        [0xC0000E] = "CounterThirdMirror",
        [0xC00011] = "Psg"
    };

    public string? Name(uint address)
    {
        if (names.TryGetValue(address, out var name))
        {
            return $"{Type}.{name}";
        }

        if (names.TryGetValue(address - 1, out var below) && address < 0xC00010)
        {
            return $"{Type}.{below} + 1";
        }

        return null;
    }
}
