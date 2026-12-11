namespace GenesisRecompiler.Tests.Programs;

public sealed class VideoPortProgram
{
    private const uint DataPort = 0x00C00000;
    private const uint ControlPort = 0x00C00004;
    private const ushort DataPortLow = 0x0000;
    private const ushort ControlPortLow = 0x0004;
    private const uint ProgramStart = 0x200;
    private const int InstructionPairsPerFrame = 8000;
    private readonly List<ushort> words = [];

    public VideoPortProgram Register(int register, int value)
    {
        return Control((ushort)(0x8000 | (register << 8) | value));
    }

    public VideoPortProgram Control(ushort value)
    {
        words.AddRange([0x33FC, value, (ushort)(ControlPort >> 16), ControlPortLow]);
        return this;
    }

    public VideoPortProgram VramWrite(int address)
    {
        return Command(0x4000 | (address & 0x3FFF), address >> 14);
    }

    public VideoPortProgram CramWrite(int address)
    {
        return Command(0xC000 | (address & 0x7F), 0);
    }

    public VideoPortProgram VsramWrite(int address)
    {
        return Command(0x4000 | (address & 0x7F), 0x10);
    }

    public VideoPortProgram Data(params ushort[] values)
    {
        foreach (var value in values)
        {
            words.AddRange([0x33FC, value, (ushort)(DataPort >> 16), DataPortLow]);
        }

        return this;
    }

    public VideoPortProgram WaitFrames(int frames)
    {
        var count = frames * InstructionPairsPerFrame;
        words.AddRange([0x203C, (ushort)(count >> 16), (ushort)count, 0x5380, 0x66FC]);
        return this;
    }

    public byte[] Build()
    {
        var rom = new HandAssembledRom(0x1000)
            .Long(0x00, 0x00FFFE00)
            .Long(0x04, ProgramStart)
            .Words(ProgramStart, [.. words, 0x60FE]);
        return rom.Bytes;
    }

    private VideoPortProgram Command(int first, int second)
    {
        words.AddRange([0x23FC, (ushort)first, (ushort)second, (ushort)(ControlPort >> 16), ControlPortLow]);
        return this;
    }
}
