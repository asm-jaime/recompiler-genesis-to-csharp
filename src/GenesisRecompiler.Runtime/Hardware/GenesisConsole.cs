using System.Buffers.Binary;
using GenesisRecompiler.Runtime.Video;

namespace GenesisRecompiler.Runtime.Hardware;

public sealed class GenesisConsole : IRecompiledMemory, IRecompiledDevices, IRecompiledVideo, IRecompiledSound
{
    private const uint NeverReturns = 0xFFFFFFFF;
    private const ushort PowerOnStatus = 0x2700;
    private const uint ResetVector = 4;
    public const int MasterCyclesPerLine = 3420;
    private const int MasterCyclesPerInstruction = 56;
    private const int SoundCyclesDivider = 15;
    private const int VerticalInterruptVector = 30;
    private const int HorizontalInterruptVector = 28;
    private readonly byte[] rom;
    private readonly RecompiledMachine machine;
    private readonly IRecompiledProgram program;
    private readonly Z80Cpu sound;
    private readonly VideoPortAdapter vdp;
    private readonly VideoRegisters registers;
    private VideoUploadRecorder? uploadRecorder;
    private bool markUploadsDrawn;
    private readonly List<(long Time, Action Action)> events = [];
    private int nextEvent;
    private long cycles;
    private long soundCycles;
    private long frameStart;
    private int horizontalCounter = 255;
    private int interruptLevel;
    private bool firstFrame = true;

    public GenesisConsole(byte[] rom, Func<RecompiledMachine, IRecompiledProgram> createProgram, byte[]? savedRam = null)
    {
        this.rom = rom;
        Clock = new VideoClock();
        VideoMemory = new VideoMemory();
        registers = VideoMemory.Registers;
        vdp = new VideoPortAdapter(Clock, VideoMemory, registers);
        Bus = new GenesisBus(rom, Clock, vdp);
        Clock.LinesPerFrame = Bus.Region.LinesPerFrame;
        vdp.ReadDmaWord = address => Bus.ReadWord(address, M68000AccessKind.Read, true);
        Video = new VideoScene(VideoMemory);
        if (savedRam is not null)
        {
            savedRam.CopyTo(Bus.Sram, 0);
        }

        Renderer = new SceneRenderer(Video, VideoMemory, Clock) { PlayMode = true };
        machine = new RecompiledMachine(this) { Devices = this, Video = this };
        program = createProgram(machine);
        sound = new Z80Cpu(Bus);
        Bus.Z80Reset = sound.Reset;
        Bus.Z80Resumed = () => soundCycles = cycles;
        Bus.SynchronizeZ80 = () => RunSound(cycles);
        vdp.InterruptChanged = UpdateInterrupt;
        Bus.InterruptAcknowledged = _ => { };
        Bus.MainBusWait = delay => cycles += delay;
    }

    public GenesisBus Bus { get; }

    public void UseZ80Programs(Z80Programs programs)
    {
        Bus.Programs = programs;
        sound.Programs = programs;
    }

    public VideoClock Clock { get; }

    public VideoMemory VideoMemory { get; }

    public VideoScene Video { get; }

    public int LinesPerFrame => Bus.Region.LinesPerFrame;

    public int MasterCyclesPerFrame => MasterCyclesPerLine * LinesPerFrame;

    public double FramesPerSecond => (double)Bus.Region.MasterClock / MasterCyclesPerFrame;


    public SceneRenderer Renderer { get; }

    public RecompiledMachine Machine => machine;

    public long Frames { get; private set; }

    public bool SoundProcessorExecuting { get; private set; }

    public GenesisAudio? Audio { get; private set; }

    public Action? FrameCompleted { get; set; }

    public CountingVideoPorts CountVideoAccesses()
    {
        var counting = new CountingVideoPorts(Bus.Video, Clock);
        Bus.Video = counting;
        return counting;
    }

    public VideoUploadRecorder RecordUploads()
    {
        markUploadsDrawn = true;
        return UploadRecorder();
    }

    public ReplacedPatterns DrawArtwork(PatternArtwork artwork)
    {
        var replaced = new ReplacedPatterns(UploadRecorder(), Video.Patterns, artwork);
        Renderer.Patterns = replaced;
        return replaced;
    }

    private VideoUploadRecorder UploadRecorder()
    {
        uploadRecorder ??= new VideoUploadRecorder(VideoMemory);
        vdp.Memory = uploadRecorder;
        return uploadRecorder;
    }

    public void Run()
    {
        machine.AddressRegisters[7] = BinaryPrimitives.ReadUInt32BigEndian(rom);
        machine.Status = PowerOnStatus;
        BeginFrame();
        program.Run(BinaryPrimitives.ReadUInt32BigEndian(rom.AsSpan((int)ResetVector)) & 0xFFFFFF, NeverReturns);
    }

    public void EnableSound(Action<short[]> output, SoundResources? resources = null)
    {
        Audio = new GenesisAudio(output, Bus.Region.MasterClock, resources);
        Audio.Attach(this);
    }

    public void SetButtons(GenesisButtons first, GenesisButtons second)
    {
        Bus.Controllers.First = first;
        Bus.Controllers.Second = second;
    }

    public void Instruction(RecompiledMachine executing, uint address)
    {
        cycles += Bus.AdditionalMasterCycles + MasterCyclesPerInstruction;
        Bus.AdditionalMasterCycles = 0;
        FinishInstructionStart(executing, address);
    }

    private void FinishInstructionStart(RecompiledMachine executing, uint address)
    {
        while (cycles >= events[nextEvent].Time)
        {
            var current = events[nextEvent];
            nextEvent++;
            current.Action();
            if (nextEvent == events.Count)
            {
                EndFrame();
            }
        }

        Clock.MasterCycles = cycles;
        if (interruptLevel > ((executing.Status >> 8) & 7))
        {
            TakeInterrupt(executing, address, interruptLevel);
        }
    }

    public uint Read(RecompiledMachine executing, uint address, RecompiledSize size)
    {
        RequireAligned(address, size);
        address &= 0xFFFFFF;
        Clock.MasterCycles = cycles;
        return size switch
        {
            RecompiledSize.Byte => Bus.ReadByte(address, M68000AccessKind.Read, true),
            RecompiledSize.Word => Bus.ReadWord(address, M68000AccessKind.Read, true),
            _ => ((uint)Bus.ReadWord(address, M68000AccessKind.Read, true) << 16) | Bus.ReadWord((address + 2) & 0xFFFFFF, M68000AccessKind.Read, true),
        };
    }

    public void Write(RecompiledMachine executing, uint address, RecompiledSize size, uint value)
    {
        RequireAligned(address, size);
        address &= 0xFFFFFF;
        Clock.MasterCycles = cycles;
        switch (size)
        {
            case RecompiledSize.Byte:
                Bus.WriteByte(address, (byte)value, M68000AccessKind.Write, true);
                break;
            case RecompiledSize.Word:
                Bus.WriteWord(address, (ushort)value, M68000AccessKind.Write, true);
                break;
            default:
                Bus.WriteWord(address, (ushort)(value >> 16), M68000AccessKind.Write, true);
                Bus.WriteWord((address + 2) & 0xFFFFFF, (ushort)value, M68000AccessKind.Write, true);
                break;
        }
    }

    public void WriteFm(int port, byte value)
    {
        Clock.MasterCycles = cycles;
        Bus.WriteMainFm(port, value);
    }

    public void WritePsg(byte value)
    {
        Clock.MasterCycles = cycles;
        Bus.SoundWrites.Typed++;
        Bus.WritePsg(value, false);
    }

    public void SetVideoRegister(VideoRegister register, byte value)
    {
        ReportVideoWrite(VideoPorts.Control, (ushort)(0x8000 | ((int)register << 8) | value));
        Bus.Video.SetRegister(register, value);
    }

    public void SetVideoAddress(VideoAccess access, int address)
    {
        var code = (int)access;
        ReportVideoWrite(VideoPorts.Control, (ushort)(((code & 3) << 14) | (address & 0x3FFF)));
        ReportVideoWrite(VideoPorts.ControlMirror, (ushort)(((code >> 2) << 4) | ((address >> 14) & 3)));
        Bus.Video.SetAddress(access, address);
    }

    public void WriteVideoData(RecompiledSize size, uint value)
    {
        if (size == RecompiledSize.Long)
        {
            ReportVideoWrite(VideoPorts.Data, (ushort)(value >> 16));
            Bus.Video.WriteData((ushort)(value >> 16));
            ReportVideoWrite(VideoPorts.DataMirror, (ushort)value);
            Bus.Video.WriteData((ushort)value);
            return;
        }

        ReportVideoWrite(VideoPorts.Data, (ushort)value);
        Bus.Video.WriteData((ushort)value);
    }

    private void ReportVideoWrite(uint port, ushort value)
    {
        Clock.MasterCycles = cycles;
        Bus.PortWritten?.Invoke(new GenesisPortWrite("VDP", port, 2, value));
    }

    private void TakeInterrupt(RecompiledMachine executing, uint address, int level)
    {
        Acknowledge();
        var status = executing.Status;
        executing.PushLong(address);
        executing.PushWord(status);
        executing.Status = (ushort)((status & 0xF8FF) | 0x2000 | (level << 8));
        var vector = VerticalInterruptVector;
        if (level == 4)
        {
            vector = HorizontalInterruptVector;
        }

        program.Call(BinaryPrimitives.ReadUInt32BigEndian(rom.AsSpan(vector * 4)) & 0xFFFFFF);
        executing.RequireReturn(address);
    }

    private void RequireAligned(uint address, RecompiledSize size)
    {
        if (size != RecompiledSize.Byte && (address & 1) != 0)
        {
            throw new RecompiledAddressError($"{size} access at odd address {address & 0xFFFFFF:X6} raises an address error");
        }
    }

    private void Acknowledge()
    {
        if (vdp.VerticalInterruptPending && interruptLevel == 6)
        {
            vdp.AcknowledgeVerticalInterrupt();
        }
        else
        {
            vdp.AcknowledgeHorizontalInterrupt();
        }

        UpdateInterrupt();
    }

    private void BeginFrame()
    {
        events.Clear();
        nextEvent = 0;
        Bus.FrameStart = frameStart;
        vdp.BeginFrame(frameStart);
        if (firstFrame is false)
        {
            Renderer.BeginFrame();
            Clock.ActiveHeight = registers.Mode5 switch
            {
                false => 192,
                true => 224
            };
        }

        vdp.EnterVerticalBlank();
        var activeHeight = Clock.ActiveHeight;
        SetLine(activeHeight, frameStart);
        TickHorizontalCounter(false);
        var frameInterruptCycle = 770;
        if (registers.WideMode)
        {
            frameInterruptCycle = 788;
        }

        if (firstFrame is false)
        {
            events.Add((frameStart + frameInterruptCycle, () =>
            {
                vdp.RaiseVerticalInterrupt();
                UpdateInterrupt();
                sound.SetInterruptLine(true);
            }));
        }

        var elapsed = (long)MasterCyclesPerLine;
        events.Add((frameStart + elapsed, () =>
        {
            RunSound(cycles);
            sound.SetInterruptLine(false);
        }));
        for (var line = activeHeight + 1; line < LinesPerFrame; line++)
        {
            var current = line;
            var start = frameStart + elapsed;
            events.Add((start, () =>
            {
                RunSound(start);
                if (current == LinesPerFrame - 1)
                {
                    vdp.LeaveVerticalBlank();
                    horizontalCounter = registers.HorizontalInterruptCounter;
                }

                SetLine(current, start);
                if (current == LinesPerFrame - 1 && registers.DisplayEnabled)
                {
                    Renderer.PrepareSprites(0);
                }
            }));
            elapsed += MasterCyclesPerLine;
        }

        for (var line = 0; line < activeHeight; line++)
        {
            var current = line;
            var start = frameStart + elapsed;
            events.Add((start, () =>
            {
                RunSound(start);
                SetLine(current, start);
                Renderer.RenderLine(current);
                TickHorizontalCounter(true);
            }));
            elapsed += MasterCyclesPerLine;
        }

        events.Add((frameStart + elapsed, () => RunSound(frameStart + MasterCyclesPerFrame)));
    }

    private void EndFrame()
    {
        Audio?.FinishFrame(frameStart + MasterCyclesPerFrame);
        frameStart += MasterCyclesPerFrame;
        firstFrame = false;
        Frames++;
        if (markUploadsDrawn)
        {
            uploadRecorder?.MarkDrawn(Video, Frames);
        }
        FrameCompleted?.Invoke();
        BeginFrame();
    }

    private void SetLine(int line, long start)
    {
        Clock.Line = line;
        Clock.LineStart = start;
        Clock.MasterCycles = start;
    }

    private void TickHorizontalCounter(bool decrement)
    {
        if (horizontalCounter == 0)
        {
            if (decrement)
            {
                horizontalCounter = registers.HorizontalInterruptCounter;
            }

            vdp.RaiseHorizontalInterrupt();
            UpdateInterrupt();
        }
        else if (decrement)
        {
            horizontalCounter--;
        }
    }

    private void UpdateInterrupt()
    {
        var level = 0;
        if (vdp.HorizontalInterruptPending && registers.HorizontalInterruptEnabled)
        {
            level = 4;
        }

        if (vdp.VerticalInterruptPending && registers.VerticalInterruptEnabled)
        {
            level = 6;
        }

        interruptLevel = level;
    }

    private void RunSound(long target)
    {
        if (Bus.Z80Running is false)
        {
            soundCycles = target;
            return;
        }

        if (soundCycles < target)
        {
            Bus.Programs?.BeforeExecution(Bus.Z80Ram);
        }

        while (soundCycles < target)
        {
            Bus.SoundMasterCycles = soundCycles - frameStart;
            Bus.SoundAccessCycles = 0;
            SoundProcessorExecuting = true;
            int instructionCycles;
            try
            {
                instructionCycles = sound.Step() * SoundCyclesDivider;
            }
            finally
            {
                SoundProcessorExecuting = false;
            }

            soundCycles = Bus.SoundMasterCycles + frameStart + instructionCycles;
        }
    }
}
