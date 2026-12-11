using GenesisRecompiler.Runtime.Hardware;

namespace GenesisRecompiler.Comparator;

public sealed class ConsoleState
{
    private const int VramSize = 65536;
    private const int CramSize = 128;
    private const int VsramSize = 80;
    private const int RegisterCount = 24;

    public ConsoleState(GenesisConsole console, IReadOnlyList<string> soundWrites)
    {
        Frame = console.Frames;
        Ram = console.Bus.Ram.ToArray();
        Vram = new byte[VramSize];
        for (var address = 0; address < VramSize; address++)
        {
            Vram[address] = console.VideoMemory.ReadVram(address);
        }

        Cram = Words(CramSize, console.VideoMemory.ReadCram);
        Vsram = Words(VsramSize, console.VideoMemory.ReadVsram);
        Registers = new byte[RegisterCount];
        for (var register = 0; register < RegisterCount; register++)
        {
            Registers[register] = console.VideoMemory.ReadRegister(register);
        }

        Width = console.Renderer.Width;
        Rgb = console.Renderer.Rgb.ToArray();
        SoundWrites = soundWrites.ToList();
    }

    public long Frame { get; }

    public byte[] Ram { get; }

    public byte[] Vram { get; }

    public byte[] Cram { get; }

    public byte[] Vsram { get; }

    public byte[] Registers { get; }

    public int Width { get; }

    public byte[] Rgb { get; }

    public IReadOnlyList<string> SoundWrites { get; }

    public string? Difference(ConsoleState other)
    {
        var parts = new List<string>();
        Add(parts, "RAM", 0xFF0000, Ram, other.Ram);
        Add(parts, "VRAM", 0, Vram, other.Vram);
        Add(parts, "CRAM", 0, Cram, other.Cram);
        Add(parts, "VSRAM", 0, Vsram, other.Vsram);
        Add(parts, "VDP register", 0, Registers, other.Registers);
        if (Width != other.Width || Rgb.AsSpan().SequenceEqual(other.Rgb) is false)
        {
            parts.Add("picture");
        }

        if (SoundWrites.SequenceEqual(other.SoundWrites) is false)
        {
            parts.Add($"sound writes ({SoundWrites.Count} / {other.SoundWrites.Count})");
        }

        if (parts.Count == 0)
        {
            return null;
        }

        return string.Join("; ", parts);
    }

    private void Add(List<string> parts, string name, int origin, byte[] mine, byte[] theirs)
    {
        var differing = Enumerable.Range(0, mine.Length).Where(index => mine[index] != theirs[index]).ToList();
        if (differing.Count == 0)
        {
            return;
        }

        var listed = string.Join(" ", differing.Take(8).Select(index => $"{origin + index:X6}:{mine[index]:X2}/{theirs[index]:X2}"));
        parts.Add($"{name} {differing.Count} bytes differ {listed}");
    }

    private byte[] Words(int size, Func<int, ushort> read)
    {
        var bytes = new byte[size];
        for (var address = 0; address < size; address += 2)
        {
            var word = read(address);
            bytes[address] = (byte)(word >> 8);
            bytes[address + 1] = (byte)word;
        }

        return bytes;
    }
}
