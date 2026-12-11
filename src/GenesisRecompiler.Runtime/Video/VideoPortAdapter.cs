namespace GenesisRecompiler.Runtime.Video;

public sealed class VideoPortAdapter : IVideoPorts
{
    private const int CyclesPerLine = 3420;
    private const int VerticalBlankStatus = 8;
    private const int VerticalInterruptStatus = 0x80;
    private const int HorizontalBlankStatus = 4;
    private const int FifoEmptyStatus = 0x200;
    private readonly VideoClock clock;
    private readonly VideoRegisters registers;
    private IVideoMemory memory;
    private ushort address;
    private int code;
    private bool pending;
    private bool fillPending;
    private bool verticalBlank;
    private ushort? counterLatch;
    private VideoUpload? portUpload;

    public VideoPortAdapter(VideoClock clock, IVideoMemory memory, VideoRegisters registers)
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
    public void BeginFrame(long cycles)
    {
        clock.FrameStart = cycles;
        clock.MasterCycles = cycles;
    }

    public void EnterVerticalBlank()
    {
        verticalBlank = true;
    }

    public void LeaveVerticalBlank()
    {
        verticalBlank = false;
    }

    public void RaiseVerticalInterrupt()
    {
        VerticalInterruptPending = true;
    }

    public void AcknowledgeVerticalInterrupt()
    {
        VerticalInterruptPending = false;
    }

    public void RaiseHorizontalInterrupt()
    {
        HorizontalInterruptPending = true;
    }

    public void AcknowledgeHorizontalInterrupt()
    {
        HorizontalInterruptPending = false;
    }

    public void WriteControl(ushort value)
    {
        if (pending)
        {
            portUpload = null;
            pending = false;
            address = (ushort)(((value & 3) << 14) | (address & 0x3FFF));
            code = (code & 3) | ((value >> 2) & 0x3C);
            StartDma();
            return;
        }

        if ((value & 0xC000) == 0x8000)
        {
            SetRegister((VideoRegister)((value >> 8) & 0x1F), (byte)value);
            return;
        }

        portUpload = null;
        address = (ushort)((address & 0xC000) | (value & 0x3FFF));
        code = (code & 0x3C) | (value >> 14);
        pending = true;
    }

    public void SetRegister(VideoRegister register, byte value)
    {
        var word = (ushort)(0x8000 | ((int)register << 8) | value);
        if (pending)
        {
            WriteControl(word);
            return;
        }

        portUpload = null;
        address = (ushort)((address & 0xC000) | (word & 0x3FFF));
        code = (code & 0x3C) | 2;
        var index = (int)register;
        if (index >= registers.Count)
        {
            return;
        }

        var previous = registers[index];
        var counter = ReadCounter();
        memory.WriteRegister(index, value);
        if (index == 0 && ((previous ^ value) & 2) != 0)
        {
            counterLatch = null;
            if ((value & 2) != 0)
            {
                counterLatch = counter;
            }
        }

        InterruptChanged?.Invoke();
    }

    public void SetAddress(VideoAccess access, int target)
    {
        if (pending)
        {
            var command = (uint)access;
            WriteControl((ushort)(((command & 3) << 14) | ((uint)target & 0x3FFF)));
            WriteControl((ushort)(((command >> 2) << 4) | (((uint)target >> 14) & 3)));
            return;
        }

        portUpload = null;
        address = (ushort)target;
        code = (int)access;
        StartDma();
    }

    public void WriteData(ushort value)
    {
        pending = false;
        portUpload ??= new VideoUpload(VideoUploadKind.DataPort, Target(), address, registers.AutoIncrement, -1);
        memory.BeginUpload(portUpload);
        Store(value);
        address += (ushort)registers.AutoIncrement;
        if (fillPending)
        {
            fillPending = false;
            Fill(value);
        }
    }

    public ushort ReadData()
    {
        pending = false;
        var result = (code & 0x1F) switch
        {
            0 => (memory.ReadVram(address & 0xFFFE) << 8) | memory.ReadVram((address & 0xFFFE) + 1),
            4 => memory.ReadVsram(VsramAddress()),
            8 => UnpackColor(memory.ReadCram(address & 0x7E)),
            12 => memory.ReadVram(address ^ 1),
            _ => 0
        };
        address += (ushort)registers.AutoIncrement;
        return (ushort)result;
    }

    public ushort ReadStatus(int readDelay)
    {
        pending = false;
        var value = FifoEmptyStatus;
        if (verticalBlank || registers.DisplayEnabled is false)
        {
            value |= VerticalBlankStatus;
        }

        if (VerticalInterruptPending)
        {
            value |= VerticalInterruptStatus;
        }

        var offset = clock.MasterCycles + readDelay - clock.LineStart;
        var start = registers.WideMode switch { false => 280, true => 228 };
        var end = registers.WideMode switch { false => 860, true => 872 };
        if (offset >= start && offset < end)
        {
            value |= HorizontalBlankStatus;
        }

        return (ushort)value;
    }

    public ushort ReadCounter()
    {
        if (counterLatch is { } latched)
        {
            return latched;
        }

        var cycles = (int)((clock.MasterCycles - clock.LineStart) % CyclesPerLine);
        var horizontal = registers.WideMode switch
        {
            false => (cycles * 171 / CyclesPerLine + 0x85) & 0xFF,
            true => (cycles * 210 / CyclesPerLine + 0xA5) & 0xFF
        };
        var vertical = clock.Line;
        var maximum = registers.VerticalCounterMode switch { 1 => 0xEA, 3 => 0x106, _ => 0xDA };
        if (vertical > maximum)
        {
            vertical -= clock.LinesPerFrame;
        }

        return (ushort)(((vertical & 0xFF) << 8) | horizontal);
    }

    private void StartDma()
    {
        if ((code & 0x20) == 0 || registers.DmaEnabled is false)
        {
            return;
        }

        var length = registers.DmaLength;
        if (length == 0)
        {
            length = 0x10000;
        }

        switch (registers.DmaKind)
        {
            case 2:
                fillPending = true;
                return;
            case 3 when (code & 0x10) != 0:
                Copy(length);
                break;
            case 3:
                break;
            default:
                FromMemory(length);
                break;
        }

        EndDma();
    }

    private void FromMemory(int length)
    {
        var source = registers.DmaSource;
        memory.BeginUpload(new VideoUpload(VideoUploadKind.BusDma, Target(), address, registers.AutoIncrement, (registers.DmaSourceHigh << 17) | (source << 1)));
        for (var word = 0; word < length; word++)
        {
            Store(ReadDmaWord!(((uint)registers.DmaSourceHigh << 17) | ((uint)source << 1)));
            source = (source + 1) & 0xFFFF;
            address += (ushort)registers.AutoIncrement;
        }
    }

    private void Copy(int length)
    {
        var source = registers.DmaSource;
        memory.BeginUpload(new VideoUpload(VideoUploadKind.Copy, VideoTarget.Vram, address, registers.AutoIncrement, source));
        for (var count = 0; count < length; count++)
        {
            memory.CopyVram(address ^ 1, source ^ 1);
            source = (source + 1) & 0xFFFF;
            address += (ushort)registers.AutoIncrement;
        }
    }

    private void Fill(ushort value)
    {
        var length = registers.DmaLength;
        if (length == 0)
        {
            length = 0x10000;
        }

        memory.BeginUpload(new VideoUpload(VideoUploadKind.Fill, VideoTarget.Vram, address, registers.AutoIncrement, -1));
        for (var count = 0; count < length; count++)
        {
            memory.WriteVram(address ^ 1, (byte)(value >> 8));
            address += (ushort)registers.AutoIncrement;
        }

        EndDma();
    }

    private void EndDma()
    {
        var source = registers.DmaSource + registers.DmaLength;
        memory.WriteRegister(21, (byte)source);
        memory.WriteRegister(22, (byte)(source >> 8));
        memory.WriteRegister(19, 0);
        memory.WriteRegister(20, 0);
    }

    private void Store(ushort value)
    {
        switch (code & 0xF)
        {
            case 1:
                memory.WriteVram(address, (byte)(value >> 8));
                memory.WriteVram(address ^ 1, (byte)value);
                break;
            case 3:
                memory.WriteCram(address & 0x7E, (ushort)(((value >> 1) & 7) | ((value >> 2) & 0x38) | ((value >> 3) & 0x1C0)));
                break;
            case 5 when (address & 0x7F) < 0x50:
                memory.WriteVsram(address & 0x7E, (ushort)(value & 0x7FF));
                break;
        }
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

    private int VsramAddress()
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
