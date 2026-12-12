namespace GenesisRecompiler.Comparator.Emulator;

public sealed class GenesisVdp
{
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
    private readonly long[] fifoCycles = new long[4];
    private readonly ushort[] fifo = new ushort[4];
    private readonly int[] narrowSlots = [230, 510, 810, 970, 1130, 1450, 1610, 1770, 2090, 2250, 2410, 2730, 2890, 3050, 3350, 3370];
    private readonly int[] wideSlots = [352, 820, 948, 1076, 1332, 1460, 1588, 1844, 1972, 2100, 2356, 2484, 2612, 2868, 2996, 3124, 3364, 3380];
    private int fifoIndex;
    private bool dmaWriting;
    private ushort? counterLatch = 0;
    private readonly int[] wideSyncTransitions = [288, 304, 321, 341, 361, 381, 399, 419, 439, 459, 478, 497, 517, 537, 557, 575, 595, 615, 635, 652];

    public byte[] Vram { get; } = new byte[65536];
    public byte[] Cram { get; } = new byte[128];
    public byte[] Vsram { get; } = new byte[128];
    public byte[] Registers { get; } = new byte[24];
    internal byte[] SpriteCache { get; } = new byte[1024];
    public ushort Status { get; set; }
    public int Line { get; set; } = 192;
    public int LinesPerFrame { get; internal set; } = 262;
    public long LineStart { get; set; }
    public long MasterCycles { get; set; }
    public long FrameStart { get; set; }
    public int ActiveHeight { get; set; } = 192;
    public bool HorizontalInterruptPending { get; set; }
    public bool VerticalInterruptPending { get; set; }
    public Action? InterruptChanged { get; set; }
    public Action<int, byte>? RegisterWritten { get; set; }
    public Action<ushort>? StatusRead { get; set; }
    internal Action<int, byte>? RegisterWriting { get; set; }
    internal Action<int, ushort>? ColorWriting { get; set; }
    public Func<uint, ushort>? ReadDmaWord { get; set; }
    public long ProcessorWaitUntil { get; private set; }
    public ushort DataAddress => address;
    public bool MainBusDmaActive => dmaRemaining > 0 && dmaKind < 2;
    public long MainBusDmaEnd => dmaKind switch { < 2 => dmaEnd, _ => 0 };

    public GenesisVdp()
    {
        Registers[10] = 0xFF;
    }

    public void BeginFrame(long cycles)
    {
        FrameStart = cycles;
        MasterCycles = cycles;
        Array.Clear(fifoCycles);
        dmaEnd = 0;
    }

    public void WriteControl(ushort value)
    {
        if (pending is false)
        {
            address = (ushort)(addressLatch | (value & 0x3FFF));
            code = (code & 0x3C) | (value >> 14);
            if ((value & 0xC000) == 0x8000)
            {
                var register = (value >> 8) & 0x1F;
                if (register < Registers.Length && (register < 11 || (Registers[1] & 4) != 0))
                {
                    var previous = Registers[register];
                    RegisterWriting?.Invoke(register, (byte)value);
                    var counter = ReadCounter();
                    Registers[register] = (byte)value;
                    RegisterWritten?.Invoke(register, previous);
                    if (register == 0 && ((previous ^ value) & 2) != 0 && (Registers[1] & 4) != 0)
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
                        if ((value & 4) == 0 || (Registers[0] & 2) != 0)
                        {
                            counterLatch = ReadCounter();
                        }
                    }
                    InterruptChanged?.Invoke();
                }
            }
            else
            {
                pending = (Registers[1] & 4) != 0;
            }
            return;
        }

        pending = false;
        addressLatch = (ushort)((value & 3) << 14);
        address = (ushort)(addressLatch | (address & 0x3FFF));
        code = (code & 3) | ((value >> 2) & 0x3C);
        if ((code & 0x20) != 0 && (Registers[1] & 0x10) != 0)
        {
            dmaKind = Registers[23] >> 6;
            if (dmaKind == 2)
            {
                fillPending = true;
                Status |= 2;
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
        if ((Registers[1] & 4) is 0 && (code & 2) is 0)
        {
            var destination = ((address << 1) & 0x3FC) | ((address & 0x200) >> 8) | (address & 0x3C00);
            if ((address & 1) is 1)
            {
                value = (ushort)((value >> 8) | (value << 8));
            }
            Vram[destination] = (byte)(value >> 8);
            Vram[destination + 1] = (byte)value;
            address = (ushort)(address + Registers[15] + 1);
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
                WriteVramByte(address, (byte)(value >> 8));
                WriteVramByte(address ^ 1, (byte)value);
                break;
            }
            case 3:
            {
                var packed = ((value >> 1) & 7) | ((value >> 2) & 0x38) | ((value >> 3) & 0x1C0);
                ColorWriting?.Invoke(address & 0x7E, (ushort)packed);
                StoreWord(Cram, address & 0x7E, (ushort)packed);
                break;
            }
            case 5:
            {
                if ((address & 0x7F) < 0x50)
                {
                    StoreWord(Vsram, address & 0x7E, (ushort)(value & 0x7FF));
                }
                break;
            }
        }
        address += Registers[15];
        if (fillPending)
        {
            BeginDma();
            fillPending = false;
        }
    }

    private void BeginDma()
    {
        dmaRemaining = (Registers[20] << 8) | Registers[19];
        if (dmaRemaining == 0)
        {
            dmaRemaining = 65536;
        }
        dmaSource = (Registers[22] << 8) | Registers[21];
        AdvanceDma();
    }

    public void AdvanceDma()
    {
        if (dmaRemaining == 0)
        {
            return;
        }
        var rate = 16;
        if ((Registers[12] & 1) != 0)
        {
            rate = 18;
        }
        if ((Status & 8) != 0 || (Registers[1] & 0x40) == 0)
        {
            rate = (Registers[12] & 1) switch { 0 => 166, _ => 204 };
        }
        if (dmaKind < 2 && (code & 6) != 0)
        {
            rate = rate switch { 166 => 161, 204 => 198, _ => rate };
        }
        else if (dmaKind < 2 || dmaKind == 3)
        {
            rate >>= 1;
        }
        var start = MasterCycles;
        if (fillPending)
        {
            start += 2 * (3420 / rate);
        }
        var available = LineStart + 3420 - start;
        if ((Status & 8) != 0)
        {
            available = LineStart - ((Line - ActiveHeight) * 3420L) + ((LinesPerFrame - ActiveHeight - 1) * 3420L) - start;
        }
        var count = (int)(unchecked((uint)(available * rate)) / 3420);
        if (dmaRemaining < count)
        {
            count = dmaRemaining;
            available = count * 3420L / rate;
        }
        dmaEnd = start + available;
        if (dmaKind < 2)
        {
            ProcessorWaitUntil = dmaEnd;
        }
        else
        {
            Status |= 2;
        }
        for (var transfer = 0; transfer < count; transfer++)
        {
            if (dmaKind < 2)
            {
                var source = ((uint)(Registers[23] & 0x7F) << 17) | ((uint)dmaSource << 1);
                WriteDmaData(ReadDmaWord!(source));
                dmaSource = (dmaSource + 1) & 0xFFFF;
            }
            else if (dmaKind == 3)
            {
                if ((code & 0x10) != 0)
                {
                    WriteVramByte(address ^ 1, Vram[dmaSource ^ 1]);
                    dmaSource = (dmaSource + 1) & 0xFFFF;
                    address += Registers[15];
                }
            }
            else
            {
                WriteVramByte(address ^ 1, (byte)(lastData >> 8));
                address += Registers[15];
            }
        }
        dmaRemaining -= count;
        if (dmaRemaining == 0)
        {
            var source = ((Registers[22] << 8) | Registers[21]) + ((Registers[20] << 8) | Registers[19]);
            Registers[21] = (byte)source;
            Registers[22] = (byte)(source >> 8);
            Registers[19] = 0;
            Registers[20] = 0;
        }
    }

    private void WriteVramByte(int offset, byte value)
    {
        Vram[offset] = value;
        var baseMask = (Registers[12] & 1) switch { 0 => 0xFE00, _ => 0xFC00 };
        var table = (Registers[5] << 9) & baseMask;
        if ((offset & baseMask) == table)
        {
            SpriteCache[offset & (baseMask ^ 0xFFFF)] = value;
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
            0 => ReadWord(Vram, address & 0xFFFE),
            4 => ReadWord(Vsram, VsramReadAddress()) | (fifo[fifoIndex] & 0xF800),
            8 => UnpackColor(ReadWord(Cram, address & 0x7E)) | (fifo[fifoIndex] & 0xF111),
            12 => Vram[address ^ 1] | (fifo[fifoIndex] & 0xFF00),
            _ => 0
        };
        address += Registers[15];
        return (ushort)result;
    }

    public ushort ReadStatus(int readDelay = 0)
    {
        pending = false;
        var readCycles = MasterCycles + readDelay;
        if (dmaRemaining == 0 && readCycles >= dmaEnd)
        {
            Status &= 0xFFFD;
        }
        var value = (int)Status;
        if (readCycles >= fifoCycles[(fifoIndex + 3) & 3])
        {
            value |= 0x200;
        }
        else if (readCycles < fifoCycles[fifoIndex])
        {
            value |= 0x100;
        }
        Status &= 0xFF9F;
        if ((Registers[1] & 0x40) == 0)
        {
            value |= 8;
        }
        var offset = readCycles - LineStart;
        var interruptCycle = (Registers[12] & 1) switch { 0 => 770, _ => 788 };
        if (Line == ActiveHeight && MasterCycles - LineStart < interruptCycle && offset >= interruptCycle)
        {
            value |= 0x80;
        }
        var start = 280;
        var end = 860;
        if ((Registers[12] & 1) != 0)
        {
            start = 228;
            end = 872;
        }
        if (offset >= start && offset < end)
        {
            value |= 4;
        }
        StatusRead?.Invoke((ushort)value);
        return (ushort)value;
    }

    public ushort ReadCounter()
    {
        if (counterLatch is { } latched && (Registers[1] & 4) != 0)
        {
            return latched;
        }
        var horizontal = ReadHorizontalCounter();
        if (counterLatch is { } frozen)
        {
            horizontal = frozen & 0xFF;
        }
        var vertical = Line;
        if (MasterCycles - LineStart >= 3420)
        {
            vertical = (vertical + 1) % LinesPerFrame;
        }
        var maximum = ((Registers[1] >> 2) & 3) switch { 1 => 0xEA, 3 => 0x106, _ => 0xDA };
        if (vertical > maximum)
        {
            vertical -= LinesPerFrame;
        }
        return (ushort)(((vertical & 0xFF) << 8) | horizontal);
    }

    private int ReadHorizontalCounter()
    {
        var cycles = (int)((MasterCycles - FrameStart) % 3420);
        if ((Registers[12] & 1) == 0)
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
        if ((Status & 8) != 0 || (Registers[1] & 0x40) == 0)
        {
            return;
        }
        var cycles = MasterCycles;
        if (cycles < fifoCycles[(fifoIndex + 3) & 3])
        {
            if (cycles < fifoCycles[fifoIndex])
            {
                MasterCycles = FrameStart + ((fifoCycles[fifoIndex] - FrameStart + 6) / 7 * 7);
                ProcessorWaitUntil = MasterCycles;
            }
            cycles = fifoCycles[(fifoIndex + 3) & 3];
        }
        var slots = narrowSlots;
        if ((Registers[12] & 1) != 0)
        {
            slots = wideSlots;
        }
        var offset = cycles - LineStart;
        var slotIndex = 0;
        while (offset >= SlotCycles(slots, slotIndex))
        {
            slotIndex++;
        }
        if ((code & 6) == 0)
        {
            slotIndex++;
        }
        fifoCycles[fifoIndex] = LineStart + SlotCycles(slots, slotIndex);
    }

    private long SlotCycles(int[] slots, int slotIndex)
    {
        return (slotIndex / slots.Length * 3420L) + slots[slotIndex % slots.Length];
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

    private ushort ReadWord(byte[] memory, int offset)
    {
        return (ushort)((memory[offset] << 8) | memory[offset + 1]);
    }

    private void StoreWord(byte[] memory, int offset, ushort value)
    {
        memory[offset] = (byte)(value >> 8);
        memory[offset + 1] = (byte)value;
    }
}
