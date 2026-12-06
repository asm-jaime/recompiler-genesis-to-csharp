using System.Buffers.Binary;

namespace GenesisRecompiler.Runtime.Hardware;

public sealed class GenesisConsole : IRecompiledMemory, IRecompiledDevices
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
        Bus = new GenesisBus(rom);
        if (savedRam is not null)
        {
            savedRam.CopyTo(Bus.Sram, 0);
        }

        Renderer = new GenesisRenderer(Bus.Vdp) { PlayMode = true };
        machine = new RecompiledMachine(this) { Devices = this };
        program = createProgram(machine);
        sound = new Z80Cpu(Bus);
        Bus.Z80Reset = sound.Reset;
        Bus.Z80Resumed = () => soundCycles = cycles;
        Bus.SynchronizeZ80 = () => RunSound(cycles);
        Bus.Vdp.InterruptChanged = UpdateInterrupt;
        Bus.InterruptAcknowledged = _ => { };
        Bus.MainBusWait = delay => cycles += delay;
    }

    public GenesisBus Bus { get; }

    public int LinesPerFrame => Bus.Region.LinesPerFrame;

    public int MasterCyclesPerFrame => MasterCyclesPerLine * LinesPerFrame;

    public double FramesPerSecond => (double)Bus.Region.MasterClock / MasterCyclesPerFrame;

    public GamePads Pads { get; } = new();

    public GenesisRenderer Renderer { get; }

    public RecompiledMachine Machine => machine;

    public long Frames { get; private set; }

    public bool SoundProcessorExecuting { get; private set; }

    public GenesisAudio? Audio { get; private set; }

    public Action? FrameCompleted { get; set; }

    public void Run()
    {
        machine.AddressRegisters[7] = BinaryPrimitives.ReadUInt32BigEndian(rom);
        machine.Status = PowerOnStatus;
        BeginFrame();
        program.Run(BinaryPrimitives.ReadUInt32BigEndian(rom.AsSpan((int)ResetVector)) & 0xFFFFFF, NeverReturns);
    }

    public void EnableSound(Action<short[]> output)
    {
        Audio = new GenesisAudio(output, Bus.Region.MasterClock);
        Audio.Attach(this);
    }

    public void SetButtons(GenesisButtons first, GenesisButtons second)
    {
        Pads.First = first;
        Pads.Second = second;
    }

    public void Instruction(RecompiledMachine executing, uint address)
    {
        cycles = Math.Max(cycles + Bus.AdditionalMasterCycles, Bus.Vdp.ProcessorWaitUntil) + MasterCyclesPerInstruction;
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

        Bus.Vdp.MasterCycles = cycles;
        if (interruptLevel > ((executing.Status >> 8) & 7))
        {
            TakeInterrupt(executing, address, interruptLevel);
        }
    }

    public uint Read(RecompiledMachine executing, uint address, RecompiledSize size)
    {
        RequireAligned(address, size);
        address &= 0xFFFFFF;
        Bus.Vdp.MasterCycles = cycles;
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
        Bus.Vdp.MasterCycles = cycles;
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
        if (Bus.Vdp.VerticalInterruptPending && interruptLevel == 6)
        {
            Bus.Vdp.VerticalInterruptPending = false;
            Bus.Vdp.Status &= 0xFF7F;
        }
        else
        {
            Bus.Vdp.HorizontalInterruptPending = false;
        }

        UpdateInterrupt();
    }

    private void BeginFrame()
    {
        var vdp = Bus.Vdp;
        events.Clear();
        nextEvent = 0;
        Bus.FrameStart = frameStart;
        vdp.BeginFrame(frameStart);
        if (firstFrame is false)
        {
            Renderer.BeginFrame();
            vdp.ActiveHeight = (vdp.Registers[1] & 4) switch
            {
                0 => 192,
                _ => 224
            };
        }

        vdp.Status = (ushort)((vdp.Status & 0xFEED) | 8);
        var activeHeight = vdp.ActiveHeight;
        SetLine(activeHeight, frameStart);
        TickHorizontalCounter(false);
        var frameInterruptCycle = 770;
        if ((vdp.Registers[12] & 1) != 0)
        {
            frameInterruptCycle = 788;
        }

        if (firstFrame is false)
        {
            events.Add((frameStart + frameInterruptCycle, () =>
            {
                vdp.VerticalInterruptPending = true;
                vdp.Status |= 0x80;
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
                    vdp.Status &= 0xFFF7;
                    horizontalCounter = vdp.Registers[10];
                }

                SetLine(current, start);
                if (current == LinesPerFrame - 1 && (vdp.Registers[1] & 0x40) != 0)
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
        FrameCompleted?.Invoke();
        BeginFrame();
    }

    private void SetLine(int line, long start)
    {
        Bus.Vdp.Line = line;
        Bus.Vdp.LineStart = start;
        Bus.Vdp.MasterCycles = start;
        if (line <= Bus.Vdp.ActiveHeight || line == LinesPerFrame - 1)
        {
            var waitingForDma = Bus.Vdp.MainBusDmaActive;
            Bus.Vdp.AdvanceDma();
            if (waitingForDma)
            {
                cycles = Math.Max(cycles, Bus.Vdp.ProcessorWaitUntil);
                if (Bus.Z80WaitingForDma)
                {
                    soundCycles = Bus.Vdp.MainBusDmaEnd;
                    Bus.Z80WaitingForDma = Bus.Vdp.MainBusDmaActive;
                }
            }
        }
    }

    private void TickHorizontalCounter(bool decrement)
    {
        if (horizontalCounter == 0)
        {
            if (decrement)
            {
                horizontalCounter = Bus.Vdp.Registers[10];
            }

            Bus.Vdp.HorizontalInterruptPending = true;
            UpdateInterrupt();
        }
        else if (decrement)
        {
            horizontalCounter--;
        }
    }

    private void UpdateInterrupt()
    {
        var vdp = Bus.Vdp;
        var level = 0;
        if (vdp.HorizontalInterruptPending && (vdp.Registers[0] & 0x10) != 0)
        {
            level = 4;
        }

        if (vdp.VerticalInterruptPending && (vdp.Registers[1] & 0x20) != 0)
        {
            level = 6;
        }

        interruptLevel = level;
    }

    private void RunSound(long target)
    {
        if (Bus.Z80WaitingForDma)
        {
            return;
        }

        if (Bus.Z80Running is false)
        {
            soundCycles = target;
            return;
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
