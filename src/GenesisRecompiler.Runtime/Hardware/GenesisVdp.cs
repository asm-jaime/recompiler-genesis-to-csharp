using GenesisRecompiler.Runtime.Video;

namespace GenesisRecompiler.Runtime.Hardware;

public sealed class GenesisVdp : IVideoPorts, IVideoTiming
{
    private readonly VideoClock clock;
    private IVideoMemory memory;
    private readonly VideoRegisters registers;
    private ushort address;
    private ushort addressLatch;
    private int code;
    private bool pending;
    private ushort lastData;
    private bool fillPending;
    private int dmaRemaining;
    private int dmaSource;
    private int dmaKind;
    private long dmaEnd;
    private ushort status;
    private long processorWaitUntil;
    private readonly long[] fifoCycles = new long[4];
    private readonly ushort[] fifo = new ushort[4];
    private readonly int[] narrowSlots = [230, 510, 810, 970, 1130, 1450, 1610, 1770, 2090, 2250, 2410, 2730, 2890, 3050, 3350, 3370];
    private readonly int[] wideSlots = [352, 820, 948, 1076, 1332, 1460, 1588, 1844, 1972, 2100, 2356, 2484, 2612, 2868, 2996, 3124, 3364, 3380];
    private int fifoIndex;
    private bool dmaWriting;
    private ushort? counterLatch = 0;
    private VideoUpload? portUpload;
    private VideoUpload? dmaUpload;
    private readonly int[] wideSyncTransitions = [288, 304, 321, 341, 361, 381, 399, 419, 439, 459, 478, 497, 517, 537, 557, 575, 595, 615, 635, 652];

    public GenesisVdp(VideoClock clock, IVideoMemory memory, VideoRegisters registers)
    {
        this.clock = clock;
        this.memory = memory;
        this.registers = registers;
    }

    internal IVideoMemory Memory
    {
        get => memory;
        set => memory = value;
    }

    public bool HorizontalInterruptPending { get; private set; }
    public bool VerticalInterruptPending { get; private set; }
    public Action? InterruptChanged { get; set; }
    public Func<uint, ushort>? ReadDmaWord { get; set; }
    public bool MainBusDmaActive => dmaRemaining > 0 && dmaKind < 2;
    public long MainBusDmaEnd => dmaKind switch { < 2 => dmaEnd, _ => 0 };

    public long WaitForProcessor(long cycles)
    {
        return Math.Max(cycles, processorWaitUntil);
    }

    public long WaitForMainBus(long cycles)
    {
        return Math.Max(cycles, MainBusDmaEnd);
    }

    public void EnterVerticalBlank()
    {
        status = (ushort)((status & 0xFEED) | 8);
    }

    public void LeaveVerticalBlank()
    {
        status &= 0xFFF7;
    }

    public void RaiseVerticalInterrupt()
    {
        VerticalInterruptPending = true;
        status |= 0x80;
    }

    public void AcknowledgeVerticalInterrupt()
    {
        VerticalInterruptPending = false;
        status &= 0xFF7F;
    }

    public void RaiseHorizontalInterrupt()
    {
        HorizontalInterruptPending = true;
    }

    public void AcknowledgeHorizontalInterrupt()
    {
        HorizontalInterruptPending = false;
    }

    public void BeginFrame(long cycles)
    {
        clock.FrameStart = cycles;
        clock.MasterCycles = cycles;
        Array.Clear(fifoCycles);
        dmaEnd = 0;
    }

    public void WriteControl(ushort value)
    {
        portUpload = null;
        if (pending is false)
        {
            address = (ushort)(addressLatch | (value & 0x3FFF));
            code = (code & 0x3C) | (value >> 14);
            if ((value & 0xC000) == 0x8000)
            {
                var register = (value >> 8) & 0x1F;
                if (register < registers.Count && (register < 11 || registers.Mode5))
                {
                    var previous = registers[register];
                    var counter = ReadCounter();
                    memory.WriteRegister(register, (byte)value);
                    if (register == 0 && ((previous ^ value) & 2) != 0 && registers.Mode5)
                    {
                        counterLatch = null;
                        if ((value & 2) != 0)
                        {
                            counterLatch = counter;
                        }
                    }
                    if (register == 1 && ((previous ^ value) & 4) != 0)
                    {
                        counterLatch = null;
                        if ((value & 4) == 0 || registers.CounterLatched)
                        {
                            counterLatch = ReadCounter();
                        }
                    }
                    InterruptChanged?.Invoke();
                }
            }
            else
            {
                pending = registers.Mode5;
            }
            return;
        }

        pending = false;
        addressLatch = (ushort)((value & 3) << 14);
        address = (ushort)(addressLatch | (address & 0x3FFF));
        code = (code & 3) | ((value >> 2) & 0x3C);
        if ((code & 0x20) != 0 && registers.DmaEnabled)
        {
            dmaKind = registers.DmaKind;
            if (dmaKind == 2)
            {
                fillPending = true;
                status |= 2;
                dmaEnd = long.MaxValue;
            }
            else
            {
                BeginDma();
            }
        }
    }

    public void WriteData(ushort value)
    {
        pending = false;
        if (dmaWriting is false)
        {
            portUpload ??= new VideoUpload(VideoUploadKind.DataPort, Target(), address, registers.AutoIncrement, -1);
            memory.BeginUpload(portUpload);
        }
        if (registers.Mode5 is false && (code & 2) is 0)
        {
            var destination = ((address << 1) & 0x3FC) | ((address & 0x200) >> 8) | (address & 0x3C00);
            if ((address & 1) is 1)
            {
                value = (ushort)((value >> 8) | (value << 8));
            }
            memory.WriteMode4Vram(destination, (byte)(value >> 8));
            memory.WriteMode4Vram(destination + 1, (byte)value);
            address = (ushort)(address + registers.AutoIncrement + 1);
            return;
        }
        if (dmaWriting is false)
        {
            ReserveFifo();
        }
        fifo[fifoIndex] = value;
        fifoIndex = (fifoIndex + 1) & 3;
        lastData = value;
        switch (code & 0xF)
        {
            case 1:
            {
                memory.WriteVram(address, (byte)(value >> 8));
                memory.WriteVram(address ^ 1, (byte)value);
                break;
            }
            case 3:
            {
                var packed = ((value >> 1) & 7) | ((value >> 2) & 0x38) | ((value >> 3) & 0x1C0);
                memory.WriteCram(address & 0x7E, (ushort)packed);
                break;
            }
            case 5:
            {
                if ((address & 0x7F) < 0x50)
                {
                    memory.WriteVsram(address & 0x7E, (ushort)(value & 0x7FF));
                }
                break;
            }
        }
        address += (ushort)registers.AutoIncrement;
        if (fillPending)
        {
            BeginDma();
            fillPending = false;
        }
    }

    private void BeginDma()
    {
        dmaRemaining = registers.DmaLength;
        if (dmaRemaining == 0)
        {
            dmaRemaining = 65536;
        }
        dmaSource = registers.DmaSource;
        dmaUpload = dmaKind switch
        {
            < 2 => new VideoUpload(VideoUploadKind.BusDma, Target(), address, registers.AutoIncrement, (registers.DmaSourceHigh << 17) | (dmaSource << 1)),
            2 => new VideoUpload(VideoUploadKind.Fill, VideoTarget.Vram, address, registers.AutoIncrement, -1),
            _ => new VideoUpload(VideoUploadKind.Copy, VideoTarget.Vram, address, registers.AutoIncrement, dmaSource)
        };
        AdvanceDma();
    }

    public void AdvanceDma()
    {
        if (dmaRemaining == 0)
        {
            return;
        }
        var rate = 16;
        if (registers.WideMode)
        {
            rate = 18;
        }
        if ((status & 8) != 0 || registers.DisplayEnabled is false)
        {
            rate = registers.WideMode switch { false => 166, true => 204 };
        }
        if (dmaKind < 2 && (code & 6) != 0)
        {
            rate = rate switch { 166 => 161, 204 => 198, _ => rate };
        }
        else if (dmaKind < 2 || dmaKind == 3)
        {
            rate >>= 1;
        }
        var start = clock.MasterCycles;
        if (fillPending)
        {
            start += 2 * (3420 / rate);
        }
        var available = clock.LineStart + 3420 - start;
        if ((status & 8) != 0)
        {
            available = clock.LineStart - ((clock.Line - clock.ActiveHeight) * 3420L) + ((clock.LinesPerFrame - clock.ActiveHeight - 1) * 3420L) - start;
        }
        var count = (int)(unchecked((uint)(available * rate)) / 3420);
        if (dmaRemaining < count)
        {
            count = dmaRemaining;
            available = count * 3420L / rate;
        }
        dmaEnd = start + available;
        if (count > 0 && dmaUpload is not null)
        {
            memory.BeginUpload(dmaUpload);
        }
        if (dmaKind < 2)
        {
            processorWaitUntil = dmaEnd;
        }
        else
        {
            status |= 2;
        }
        for (var transfer = 0; transfer < count; transfer++)
        {
            if (dmaKind < 2)
            {
                var source = ((uint)registers.DmaSourceHigh << 17) | ((uint)dmaSource << 1);
                WriteDmaData(ReadDmaWord!(source));
                dmaSource = (dmaSource + 1) & 0xFFFF;
            }
            else if (dmaKind == 3)
            {
                if ((code & 0x10) != 0)
                {
                    memory.CopyVram(address ^ 1, dmaSource ^ 1);
                    dmaSource = (dmaSource + 1) & 0xFFFF;
                    address += (ushort)registers.AutoIncrement;
                }
            }
            else
            {
                memory.WriteVram(address ^ 1, (byte)(lastData >> 8));
                address += (ushort)registers.AutoIncrement;
            }
        }
        dmaRemaining -= count;
        if (dmaRemaining == 0)
        {
            var source = registers.DmaSource + registers.DmaLength;
            memory.WriteRegister(21, (byte)source);
            memory.WriteRegister(22, (byte)(source >> 8));
            memory.WriteRegister(19, 0);
            memory.WriteRegister(20, 0);
        }
    }

    private void WriteDmaData(ushort value)
    {
        var wasPending = fillPending;
        var previousData = lastData;
        fillPending = false;
        dmaWriting = true;
        WriteData(value);
        dmaWriting = false;
        fillPending = wasPending;
        lastData = previousData;
    }

    public ushort ReadData()
    {
        pending = false;
        var result = (code & 0x1F) switch
        {
            0 => (memory.ReadVram(address & 0xFFFE) << 8) | memory.ReadVram((address & 0xFFFE) + 1),
            4 => memory.ReadVsram(VsramReadAddress()) | (fifo[fifoIndex] & 0xF800),
            8 => UnpackColor(memory.ReadCram(address & 0x7E)) | (fifo[fifoIndex] & 0xF111),
            12 => memory.ReadVram(address ^ 1) | (fifo[fifoIndex] & 0xFF00),
            _ => 0
        };
        address += (ushort)registers.AutoIncrement;
        return (ushort)result;
    }

    public ushort ReadStatus(int readDelay)
    {
        pending = false;
        var readCycles = clock.MasterCycles + readDelay;
        if (dmaRemaining == 0 && readCycles >= dmaEnd)
        {
            status &= 0xFFFD;
        }
        var value = (int)status;
        if (readCycles >= fifoCycles[(fifoIndex + 3) & 3])
        {
            value |= 0x200;
        }
        else if (readCycles < fifoCycles[fifoIndex])
        {
            value |= 0x100;
        }
        status &= 0xFF9F;
        if (registers.DisplayEnabled is false)
        {
            value |= 8;
        }
        var offset = readCycles - clock.LineStart;
        var interruptCycle = registers.WideMode switch { false => 770, true => 788 };
        if (clock.Line == clock.ActiveHeight && clock.MasterCycles - clock.LineStart < interruptCycle && offset >= interruptCycle)
        {
            value |= 0x80;
        }
        var start = 280;
        var end = 860;
        if (registers.WideMode)
        {
            start = 228;
            end = 872;
        }
        if (offset >= start && offset < end)
        {
            value |= 4;
        }
        return (ushort)value;
    }

    public ushort ReadCounter()
    {
        if (counterLatch is { } latched && registers.Mode5)
        {
            return latched;
        }
        var horizontal = ReadHorizontalCounter();
        if (counterLatch is { } frozen)
        {
            horizontal = frozen & 0xFF;
        }
        var vertical = clock.Line;
        if (clock.MasterCycles - clock.LineStart >= 3420)
        {
            vertical = (vertical + 1) % clock.LinesPerFrame;
        }
        var maximum = registers.VerticalCounterMode switch { 1 => 0xEA, 3 => 0x106, _ => 0xDA };
        if (vertical > maximum)
        {
            vertical -= clock.LinesPerFrame;
        }
        return (ushort)(((vertical & 0xFF) << 8) | horizontal);
    }

    private int ReadHorizontalCounter()
    {
        var cycles = (int)((clock.MasterCycles - clock.FrameStart) % 3420);
        if (registers.WideMode is false)
        {
            if (cycles < 300)
            {
                return 0x85 + cycles / 20;
            }
            return (0xE9 + (cycles - 300) / 20) & 0xFF;
        }
        if (cycles < 280)
        {
            return 0xA5 + cycles / 16;
        }
        if (cycles >= 652)
        {
            return (0xF8 + (cycles - 652) / 16) & 0xFF;
        }
        var horizontal = 0xE4;
        foreach (var transition in wideSyncTransitions)
        {
            if (cycles < transition)
            {
                break;
            }
            horizontal++;
        }
        return horizontal;
    }

    private void ReserveFifo()
    {
        if ((status & 8) != 0 || registers.DisplayEnabled is false)
        {
            return;
        }
        var cycles = clock.MasterCycles;
        if (cycles < fifoCycles[(fifoIndex + 3) & 3])
        {
            if (cycles < fifoCycles[fifoIndex])
            {
                clock.MasterCycles = clock.FrameStart + ((fifoCycles[fifoIndex] - clock.FrameStart + 6) / 7 * 7);
                processorWaitUntil = clock.MasterCycles;
            }
            cycles = fifoCycles[(fifoIndex + 3) & 3];
        }
        var slots = narrowSlots;
        if (registers.WideMode)
        {
            slots = wideSlots;
        }
        var offset = cycles - clock.LineStart;
        var slotIndex = 0;
        while (offset >= SlotCycles(slots, slotIndex))
        {
            slotIndex++;
        }
        if ((code & 6) == 0)
        {
            slotIndex++;
        }
        fifoCycles[fifoIndex] = clock.LineStart + SlotCycles(slots, slotIndex);
    }

    private long SlotCycles(int[] slots, int slotIndex)
    {
        return (slotIndex / slots.Length * 3420L) + slots[slotIndex % slots.Length];
    }

    private VideoTarget Target()
    {
        return (code & 0xF) switch
        {
            1 => VideoTarget.Vram,
            3 => VideoTarget.Cram,
            5 => VideoTarget.Vsram,
            _ => VideoTarget.None
        };
    }

    private int VsramReadAddress()
    {
        if ((address & 0x7E) >= 0x50)
        {
            return 0;
        }
        return address & 0x7E;
    }

    private int UnpackColor(ushort value)
    {
        return ((value & 7) << 1) | ((value & 0x38) << 2) | ((value & 0x1C0) << 3);
    }
}
