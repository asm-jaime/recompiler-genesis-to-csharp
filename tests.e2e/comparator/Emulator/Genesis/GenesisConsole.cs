using GenesisRecompiler.Reference;
using GenesisRecompiler.Comparator.Emulator.Z80;

namespace GenesisRecompiler.Comparator.Emulator;

public sealed class GenesisConsole
{
    public const int MasterCyclesPerLine = 3420;
    public int LinesPerFrame => Bus.Region.LinesPerFrame;
    public int MasterCyclesPerFrame => MasterCyclesPerLine * LinesPerFrame;
    private readonly M68000Processor processor;
    private readonly Z80Cpu soundProcessor;
    private long processorCycles;
    private long soundCycles;
    private long refreshDeadline;
    private long frameStart;
    private int horizontalCounter = 255;
    private bool firstFrame = true;
    private bool frameInProgress;
    private long? resumedCycles;
    private int frameInterruptCycle = 770;
    private bool executingInstruction;
    private int interruptDelay;
    private int interruptLevel;
    private long? interruptPhaseCycles;

    public GenesisConsole(byte[] cartridge, byte[]? savedRam = null, bool renderVideo = false)
    {
        Bus = new GenesisBus(cartridge);
        processorCycles = (((LinesPerFrame - 192 + 159) * MasterCyclesPerLine + 1004) / 7 * 7) + 280;
        if (renderVideo)
        {
            Renderer = new GenesisRenderer(Bus.Vdp);
        }
        if (savedRam is not null)
        {
            savedRam.CopyTo(Bus.Sram, 0);
        }
        processor = new M68000Processor(Bus);
        Bus.HaltMainProcessor = processor.Halt;
        soundProcessor = new Z80Cpu(Bus);
        processor.Reset();
        processor.InstructionExecuting = address => InstructionExecuting?.Invoke(address);
        processor.InterruptEntered = (level, interrupted, handler) => InterruptEntered?.Invoke(level, interrupted, handler);
        soundCycles = processorCycles / 15 * 15;
        refreshDeadline = (processorCycles / 896 + 1) * 896;
        Bus.Z80Reset = soundProcessor.Reset;
        Bus.Z80Resumed = () => soundCycles = frameStart + ((processorCycles - frameStart + 14) / 15 * 15);
        Bus.SynchronizeZ80 = () => RunSound(processorCycles);
        Bus.Vdp.InterruptChanged = RegisterInterruptChanged;
        Bus.InterruptAcknowledged = AcknowledgeInterrupt;
        Bus.MainBusWait = delay => processorCycles += delay;
        Bus.ReadPrefetchedWord = () => processor.Prefetch[0];
    }

    public GenesisBus Bus { get; }
    public GenesisRenderer? Renderer { get; private set; }
    public long MasterCycles => processorCycles;
    public bool SoundProcessorExecuting { get; private set; }
    public uint[] MainProcessorState => processor.Snapshot();
    public uint[] SoundProcessorState => [soundProcessor.State.AccumulatorFlags, soundProcessor.State.RegisterBc,
        soundProcessor.State.RegisterDe, soundProcessor.State.RegisterHl, soundProcessor.State.IndexX, soundProcessor.State.IndexY,
        soundProcessor.State.ProgramCounter, soundProcessor.State.StackPointer, soundProcessor.State.AlternateAf,
        soundProcessor.State.AlternateBc, soundProcessor.State.AlternateDe, soundProcessor.State.AlternateHl, soundProcessor.State.Memptr];
    public uint ProgramCounter => processor.ProgramCounter;
    public uint StackPointer => processor.SupervisorStackPointer;
    public Action<uint>? InstructionExecuting { get; set; }
    public Action<int, uint, uint>? InterruptEntered { get; set; }
    public Action<uint>? InstructionStartingBeforeRefresh { get; set; }

    public void CopyCartridge(byte[] image)
    {
        image.CopyTo(Bus.Cartridge, 0);
    }
    public Action<uint, ushort, int, long>? InstructionCompleted { get; set; }

    public void EnableRendering()
    {
        Renderer ??= new GenesisRenderer(Bus.Vdp);
    }

    public void RunFrame(GenesisButtons first = GenesisButtons.None, GenesisButtons second = GenesisButtons.None)
    {
        Bus.FirstPad.Buttons = first;
        Bus.SecondPad.Buttons = second;
        RunFrameSteps();
    }

    private void ContinueFrame()
    {
        resumedCycles = processorCycles;
        try
        {
            RunFrameSteps();
        }
        finally
        {
            resumedCycles = null;
        }
    }

    private bool StepStarted(long stepStart)
    {
        return resumedCycles is { } resumed && stepStart <= resumed;
    }

    private void RunFrameSteps()
    {
        var vdp = Bus.Vdp;
        if (StepStarted(frameStart) is false)
        {
            frameInProgress = true;
            Bus.FrameStart = frameStart;
            vdp.BeginFrame(frameStart);
            if (firstFrame is false)
            {
                Renderer?.BeginFrame();
                vdp.ActiveHeight = (vdp.Registers[1] & 4) switch
                {
                    0 => 192,
                    _ => 224
                };
            }
            vdp.Status = (ushort)((vdp.Status & 0xFEED) | 8);
            SetLine(vdp.ActiveHeight, frameStart);
            TickHorizontalCounter(false);
            frameInterruptCycle = 770;
            if ((vdp.Registers[12] & 1) != 0)
            {
                frameInterruptCycle = 788;
            }
        }
        var activeHeight = vdp.ActiveHeight;
        if (firstFrame is false)
        {
            RunUntil(frameStart + frameInterruptCycle);
            if (StepStarted(frameStart + frameInterruptCycle) is false)
            {
                vdp.VerticalInterruptPending = true;
                vdp.Status |= 0x80;
                UpdateInterrupt();
                soundProcessor.SetInterruptLine(true);
            }
        }
        RunUntil(frameStart + MasterCyclesPerLine);
        if (StepStarted(frameStart + MasterCyclesPerLine) is false)
        {
            soundProcessor.SetInterruptLine(false);
        }

        var elapsed = (long)MasterCyclesPerLine;
        for (var line = activeHeight + 1; line < LinesPerFrame; line++)
        {
            if (StepStarted(frameStart + elapsed) is false)
            {
                if (line == LinesPerFrame - 1)
                {
                    vdp.Status &= 0xFFF7;
                    horizontalCounter = vdp.Registers[10];
                }
                SetLine(line, frameStart + elapsed);
                if (line == LinesPerFrame - 1 && (vdp.Registers[1] & 0x40) != 0)
                {
                    Renderer?.PrepareSprites(0);
                }
            }
            elapsed += MasterCyclesPerLine;
            RunUntil(frameStart + elapsed);
        }
        for (var line = 0; line < activeHeight; line++)
        {
            if (StepStarted(frameStart + elapsed) is false)
            {
                SetLine(line, frameStart + elapsed);
                Renderer?.RenderLine(line);
                TickHorizontalCounter(true);
            }
            elapsed += MasterCyclesPerLine;
            RunUntil(frameStart + elapsed);
        }
        frameStart += MasterCyclesPerFrame;
        firstFrame = false;
        frameInProgress = false;
    }

    private void SetLine(int line, long cycles)
    {
        Bus.Vdp.Line = line;
        Bus.Vdp.LineStart = cycles;
        Bus.Vdp.MasterCycles = cycles;
        if (line <= Bus.Vdp.ActiveHeight || line == LinesPerFrame - 1)
        {
            var waitingForDma = Bus.Vdp.MainBusDmaActive;
            Bus.Vdp.AdvanceDma();
            if (waitingForDma)
            {
                processorCycles = Bus.Vdp.ProcessorWaitUntil;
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

    private void RunUntil(long target)
    {
        while (processorCycles < target)
        {
            var takingInterrupt = false;
            if (interruptLevel > 0)
            {
                takingInterrupt = interruptLevel > ((processor.Snapshot()[17] >> 8) & 7);
            }
            if (takingInterrupt is false && InstructionStartingBeforeRefresh is not null)
            {
                InstructionStartingBeforeRefresh(ProgramCounter);
            }
            if (takingInterrupt is false && interruptDelay != 1 && processorCycles >= refreshDeadline)
            {
                refreshDeadline = processorCycles + 896;
                processorCycles += 14;
            }
            Bus.Vdp.MasterCycles = processorCycles;
            executingInstruction = true;
            var instruction = processor.Prefetch[0];
            Bus.InstructionMasterCycles = ReadInstructionCycles(instruction) * 7;
            var variableCycles = 0;
            if (takingInterrupt is false && (instruction & 0xFBC0) == 0x48C0 && ((instruction >> 3) & 7) >= 2)
            {
                var registerCycles = (instruction & 0x40) switch { 0 => 4, _ => 8 };
                variableCycles = System.Numerics.BitOperations.PopCount((uint)processor.Prefetch[1]) * registerCycles * 7;
            }
            else if (takingInterrupt is false && (instruction & 0xF020) == 0xE020 && (instruction & 0xC0) != 0xC0)
            {
                variableCycles = (int)(processor.Snapshot()[(instruction >> 9) & 7] & 0x3F) * 14;
            }
            uint instructionAddress = 0;
            if (InstructionCompleted is not null)
            {
                instructionAddress = ProgramCounter;
            }
            var instructionCycles = processor.Step() * 7;
            executingInstruction = false;
            if (takingInterrupt is false && (instruction & 0xF0C0) == 0x80C0)
            {
                var mode = (instruction >> 3) & 7;
                var register = instruction & 7;
                var operandCycles = mode switch
                {
                    0 => 0,
                    2 or 3 => 4,
                    4 => 6,
                    5 => 8,
                    6 => 10,
                    _ => register switch { 0 or 2 => 8, 1 => 12, 3 => 10, _ => 4 }
                };
                if (instructionCycles > (operandCycles + 10) * 7)
                {
                    variableCycles = instructionCycles - operandCycles * 7;
                }
            }
            if (takingInterrupt is false && interruptLevel > 0 && ((instruction & 0xFFC0) == 0x46C0 || instruction is 0x4E73 or 0x027C or 0x007C or 0x0A7C))
            {
                if (interruptLevel > ((processor.Snapshot()[17] >> 8) & 7))
                {
                    interruptPhaseCycles = processorCycles + Bus.AdditionalMasterCycles;
                }
            }
            InstructionCompleted?.Invoke(instructionAddress, instruction, instructionCycles / 7, processorCycles);
            if (variableCycles > 0 && processorCycles + Bus.AdditionalMasterCycles + variableCycles >= refreshDeadline)
            {
                refreshDeadline += 896;
            }
            processorCycles = Math.Max(processorCycles + Bus.AdditionalMasterCycles, Bus.Vdp.ProcessorWaitUntil) + instructionCycles;
            Bus.AdditionalMasterCycles = 0;
            if (interruptDelay > 0)
            {
                interruptDelay--;
                if (interruptDelay == 0)
                {
                    interruptPhaseCycles = processorCycles - instructionCycles;
                    UpdateInterrupt();
                }
            }
        }
        RunSound(target);
    }

    private int ReadInstructionCycles(ushort instruction)
    {
        var family = instruction >> 12;
        if (family is < 1 or > 3)
        {
            return 0;
        }
        var sourceMode = (instruction >> 3) & 7;
        var sourceRegister = instruction & 7;
        var sourceCycles = sourceMode switch
        {
            0 or 1 => 0,
            2 or 3 => 4,
            4 => 6,
            5 => 8,
            6 => 10,
            _ => sourceRegister switch { 0 or 2 => 8, 1 => 12, 3 => 10, _ => 4 }
        };
        if (family == 2 && sourceMode >= 2)
        {
            sourceCycles += 4;
        }
        var destinationMode = (instruction >> 6) & 7;
        var destinationRegister = (instruction >> 9) & 7;
        var destinationCycles = destinationMode switch
        {
            0 or 1 => 0,
            2 or 3 or 4 => 4,
            5 => 8,
            6 => 10,
            _ => destinationRegister switch { 0 => 8, _ => 12 }
        };
        if (family == 2 && destinationMode >= 2)
        {
            destinationCycles += 4;
        }
        return 4 + sourceCycles + destinationCycles;
    }

    private void RunSound(long target)
    {
        if (Bus.Z80WaitingForDma)
        {
            return;
        }
        if (Bus.Z80Running)
        {
            while (soundCycles < target)
            {
                Bus.SoundMasterCycles = soundCycles - frameStart;
                Bus.SoundAccessCycles = SoundAccessCycles();
                int instructionCycles;
                SoundProcessorExecuting = true;
                try
                {
                    instructionCycles = soundProcessor.Step() * 15;
                }
                finally
                {
                    SoundProcessorExecuting = false;
                }
                soundCycles = Bus.SoundMasterCycles + frameStart + instructionCycles;
            }
        }
        else
        {
            soundCycles = target;
        }
    }

    private int SoundAccessCycles()
    {
        var address = soundProcessor.State.ProgramCounter;
        var opcode = Bus.Z80Ram[address & 0x1FFF];
        var prefixCycles = 0;
        while (opcode is 0xDD or 0xFD)
        {
            prefixCycles += 4;
            address++;
            opcode = Bus.Z80Ram[address & 0x1FFF];
        }
        var register = (opcode >> 3) & 7;
        if (opcode == 0xED)
        {
            var extension = Bus.Z80Ram[(address + 1) & 0x1FFF];
            return extension switch
            {
                0x43 or 0x4B or 0x53 or 0x5B or 0x63 or 0x6B or 0x73 or 0x7B => 20,
                0x67 or 0x6F => 18,
                >= 0xA0 => 16,
                _ => 12
            };
        }
        if (opcode == 0xCB)
        {
            var extension = Bus.Z80Ram[(address + 1) & 0x1FFF];
            if (prefixCycles > 0)
            {
                extension = Bus.Z80Ram[(address + 2) & 0x1FFF];
                return (extension & 0xC0) switch { 0x40 => prefixCycles + 16, _ => prefixCycles + 19 };
            }
            return (extension & 0xC0) switch { 0x40 => 12, _ => 15 };
        }
        var cycles = opcode switch
        {
            0x02 or 0x0A or 0x12 or 0x1A => 7,
            0x22 or 0x2A => 16,
            0x32 or 0x3A => 13,
            0x34 or 0x35 => 11,
            0x36 => 10,
            >= 0x40 and < 0xC0 => 7,
            _ => 0
        };
        if (prefixCycles > 0 && (opcode is 0x34 or 0x35 or 0x36 || opcode >= 0x40 && opcode < 0xC0 && (register == 6 || (opcode & 7) == 6)))
        {
            return opcode switch { 0x34 or 0x35 => prefixCycles + 19, _ => prefixCycles + 15 };
        }
        return cycles + prefixCycles;
    }

    private void UpdateInterrupt()
    {
        interruptLevel = RequestedInterruptLevel();
        processor.RaiseInterrupt(interruptLevel);
    }

    private void RegisterInterruptChanged()
    {
        if (executingInstruction && RequestedInterruptLevel() > interruptLevel)
        {
            interruptDelay = 2;
            return;
        }
        UpdateInterrupt();
    }

    private int RequestedInterruptLevel()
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
        return level;
    }

    private void AcknowledgeInterrupt(int level)
    {
        var phaseCycles = interruptPhaseCycles ?? processorCycles;
        var phase = (phaseCycles - frameStart) / 7 % 10;
        Bus.AdditionalMasterCycles += (6 + ((10 - phase) % 10)) * 7;
        interruptPhaseCycles = null;
        if (Bus.Vdp.VerticalInterruptPending)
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
}
