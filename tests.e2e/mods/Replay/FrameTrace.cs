using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using GenesisRecompiler.Comparator;
using GenesisRecompiler.Runtime.Hardware;

public sealed class FrameTrace
{
    private readonly GenesisConsole console;
    private readonly List<string> writes = [];

    public FrameTrace(GenesisConsole console)
    {
        this.console = console;
        console.Bus.PortWritten += write => writes.Add($"{write.Device} {write.Address:X6} {write.Width} {write.Value:X4}");
    }

    public string Capture()
    {
        var state = new ConsoleState(console, writes);
        writes.Clear();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(state.Ram);
        hash.AppendData(state.Vram);
        hash.AppendData(state.Cram);
        hash.AppendData(state.Vsram);
        hash.AppendData(state.Registers);
        hash.AppendData(BitConverter.GetBytes(state.Width));
        hash.AppendData(state.Rgb);
        hash.AppendData(Encoding.ASCII.GetBytes(string.Join('\n', state.SoundWrites)));

        var pads = console.Bus.Controllers;
        var digest = Convert.ToHexString(hash.GetHashAndReset());
        ushort Word(int offset)
        {
            return BinaryPrimitives.ReadUInt16BigEndian(state.Ram.AsSpan(offset));
        }
        return $"{state.Frame} {(byte)pads.First} {(byte)pads.Second} {digest} "
            + $"{Word(0x80)} {Word(0x82)} {Word(0x84)} {Word(0x86)} {state.Ram[0x88]} {Word(0xA0A)} {Word(0xA16)}";
    }
}
