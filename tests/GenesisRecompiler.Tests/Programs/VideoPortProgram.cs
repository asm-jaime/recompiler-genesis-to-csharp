namespace GenesisRecompiler.Tests.Programs;

public sealed class VideoPortProgram
{
    private const uint DataPort = 0x00C00000;
    private const uint ControlPort = 0x00C00004;
    private const ushort DataPortLow = 0x0000;
    private const ushort ControlPortLow = 0x0004;
    private const uint ProgramStart = 0x200;
    private const int InstructionPairsPerFrame = 8000;
    private const uint HorizontalInterruptVector = 0x70;
    private const uint VerticalInterruptVector = 0x78;
    private const int MinimumRomSize = 0x1000;
    private readonly List<ushort> words = [];
    private readonly Dictionary<uint, uint> interruptVectors = [];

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

    public VideoPortProgram DataFromRom(params ushort[] values)
    {
        var branch = BranchOver();
        var data = words.Count;
        words.AddRange(values);
        Land(branch);
        var displacement = (data - words.Count - 1) * 2;
        words.AddRange([0x41FA, (ushort)displacement, 0x323C, (ushort)(values.Length - 1)]);
        words.AddRange([0x33D8, (ushort)(DataPort >> 16), DataPortLow, 0x51C9, 0xFFF8]);
        return this;
    }

    public VideoPortProgram Words(params ushort[] values)
    {
        words.AddRange(values);
        return this;
    }

    public VideoPortProgram WaitFrames(int frames)
    {
        return Wait(frames * InstructionPairsPerFrame);
    }

    public VideoPortProgram Wait(int instructionPairs)
    {
        words.AddRange([0x203C, (ushort)(instructionPairs >> 16), (ushort)instructionPairs, 0x5380, 0x66FC]);
        return this;
    }

    public VideoPortProgram Repeat(Func<VideoPortProgram, VideoPortProgram> body)
    {
        var start = words.Count;
        body(this);
        words.AddRange([0x6000, (ushort)((start - words.Count - 1) * 2)]);
        return this;
    }

    public VideoPortProgram HorizontalInterrupt(Func<VideoPortProgram, VideoPortProgram> handler)
    {
        return Interrupt(HorizontalInterruptVector, handler);
    }

    public VideoPortProgram VerticalInterrupt(Func<VideoPortProgram, VideoPortProgram> handler)
    {
        return Interrupt(VerticalInterruptVector, handler);
    }

    public VideoPortProgram EnableInterrupts()
    {
        words.AddRange([0x46FC, 0x2000]);
        return this;
    }

    public byte[] Build()
    {
        var end = ProgramStart + (words.Count + 1) * 2;
        var rom = new HandAssembledRom((int)Math.Max(MinimumRomSize, (end + 0xFFF) & ~0xFFF))
            .Long(0x00, 0x00FFFE00)
            .Long(0x04, ProgramStart)
            .Words(ProgramStart, [.. words, 0x60FE]);
        foreach (var (vector, handler) in interruptVectors)
        {
            rom.Long(vector, handler);
        }
        return rom.Bytes;
    }

    private VideoPortProgram Interrupt(uint vector, Func<VideoPortProgram, VideoPortProgram> handler)
    {
        var branch = BranchOver();
        interruptVectors[vector] = ProgramStart + (uint)words.Count * 2;
        handler(this);
        words.Add(0x4E73);
        Land(branch);
        return this;
    }

    private int BranchOver()
    {
        words.AddRange([0x6000, 0]);
        return words.Count - 1;
    }

    private void Land(int displacementWord)
    {
        words[displacementWord] = (ushort)((words.Count - displacementWord) * 2);
    }

    private VideoPortProgram Command(int first, int second)
    {
        words.AddRange([0x23FC, (ushort)first, (ushort)second, (ushort)(ControlPort >> 16), ControlPortLow]);
        return this;
    }
}
