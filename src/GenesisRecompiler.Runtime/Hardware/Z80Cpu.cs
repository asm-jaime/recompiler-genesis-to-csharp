namespace GenesisRecompiler.Runtime.Hardware;

public sealed partial class Z80Cpu
{
    private const int Carry = 0x01;
    private const int Subtract = 0x02;
    private const int ParityOverflow = 0x04;
    private const int Flag3 = 0x08;
    private const int HalfCarry = 0x10;
    private const int Flag5 = 0x20;
    private const int Zero = 0x40;
    private const int Sign = 0x80;

    private readonly IZ80Bus bus;
    private readonly Action[] opcodes = new Action[256];
    private readonly Action[] extendedOpcodes = new Action[256];
    private readonly Action[] bitOpcodes = new Action[256];
    private readonly Action[] indexedBitOpcodes = new Action[256];
    private readonly byte[] logicalFlags = new byte[256];
    private int indexPrefix;
    private int cycles;
    private byte previousFlagLatch;
    private bool flagsModified;
    private ushort indexedAddress;
    private bool interruptRequested;
    private bool nmiRequested;

    public Z80Cpu(IZ80Bus bus)
    {
        this.bus = bus;

        for (var opcode = 0; opcode < 256; opcode++)
        {
            var instruction = opcode;
            opcodes[opcode] = () => ExecuteBase(instruction);
            extendedOpcodes[opcode] = () => ExecuteExtended(instruction);
            bitOpcodes[opcode] = () => ExecuteBit(instruction, false);
            indexedBitOpcodes[opcode] = () => ExecuteBit(instruction, true);
            var flags = opcode & (Sign | Flag3 | Flag5);

            if (opcode == 0)
            {
                flags |= Zero;
            }

            if (HasEvenParity(opcode))
            {
                flags |= ParityOverflow;
            }

            logicalFlags[opcode] = (byte)flags;
        }
    }

    internal Z80Programs? Programs { get; set; }

    public Z80State State { get; private set; } = new();

    public void Reset()
    {
        State = new Z80State();
        interruptRequested = false;
        nmiRequested = false;
        indexPrefix = 0;
        cycles = 0;
    }

    public void SetInterruptLine(bool asserted)
    {
        interruptRequested = asserted;
    }

    public void RequestNmi()
    {
        nmiRequested = true;
    }

    public int Step()
    {
        cycles = 0;
        indexPrefix = 0;
        previousFlagLatch = State.FlagLatch;
        flagsModified = false;

        if (nmiRequested)
        {
            nmiRequested = false;
            State.Halted = false;
            State.Iff1 = false;
            State.EiDelay = false;
            State.InterruptParityPending = false;
            bus.ReadMemory(State.ProgramCounter);
            IncrementRefresh();
            Push(State.ProgramCounter);
            State.ProgramCounter = 0x66;
            State.Memptr = 0x66;
            State.FlagLatch = 0;
            return 11;
        }

        if (interruptRequested && State.Iff1 && State.EiDelay is false)
        {
            State.Halted = false;
            State.Iff1 = false;
            State.Iff2 = false;

            if (State.InterruptParityPending)
            {
                State.Flags &= unchecked((byte)~ParityOverflow);
            }

            State.InterruptParityPending = false;
            IncrementRefresh();
            var interruptOpcode = bus.AcknowledgeInterrupt();

            if (State.InterruptMode == 0)
            {
                cycles = 6;
                Dispatch(interruptOpcode);
            }
            else
            {
                Push(State.ProgramCounter);

                if (State.InterruptMode == 2)
                {
                    State.ProgramCounter = ReadWord((ushort)((State.InterruptVector << 8) | interruptOpcode));
                    cycles = 19;
                }
                else
                {
                    State.ProgramCounter = 0x38;
                    cycles = 13;
                }

                State.Memptr = State.ProgramCounter;
            }

            FinishFlags();
            return cycles;
        }

        State.EiDelay = false;
        State.InterruptParityPending = false;

        if (State.Halted)
        {
            bus.ReadMemory(State.ProgramCounter);
            IncrementRefresh();
            State.FlagLatch = 0;
            return 4;
        }

        Programs?.Begin(State.ProgramCounter);
        Dispatch(FetchOpcode());
        Programs?.End();
        FinishFlags();
        return cycles;
    }

    private void Dispatch(byte opcode)
    {
        while (opcode is 0xdd or 0xfd)
        {
            indexPrefix = opcode;
            previousFlagLatch = 0;
            opcode = FetchOpcode();
        }

        if (opcode == 0xcb)
        {
            if (indexPrefix != 0)
            {
                indexedAddress = DisplacedAddress();
                var bitOpcode = FetchByte();
                indexedBitOpcodes[bitOpcode]();
            }
            else
            {
                bitOpcodes[FetchOpcode()]();
            }

            return;
        }

        if (opcode == 0xed)
        {
            indexPrefix = 0;
            extendedOpcodes[FetchOpcode()]();
            return;
        }

        opcodes[opcode]();
    }

    private void FinishFlags()
    {
        State.FlagLatch = 0;

        if (flagsModified)
        {
            State.FlagLatch = State.Flags;
        }
    }

    private byte FetchOpcode()
    {
        var value = FetchByte();
        IncrementRefresh();
        cycles += 4;
        return value;
    }

    private byte FetchByte()
    {
        var value = bus.ReadMemory(State.ProgramCounter);
        Programs?.Fetch(State.ProgramCounter, value);
        State.ProgramCounter++;
        return value;
    }

    private ushort FetchWord()
    {
        var lowByte = FetchByte();
        return (ushort)(lowByte | (FetchByte() << 8));
    }

    private ushort ReadWord(ushort address)
    {
        var lowByte = bus.ReadMemory(address);
        return (ushort)(lowByte | (bus.ReadMemory((ushort)(address + 1)) << 8));
    }

    private void WriteWord(ushort address, ushort value)
    {
        bus.WriteMemory(address, (byte)value);
        bus.WriteMemory((ushort)(address + 1), (byte)(value >> 8));
    }

    private void Push(ushort value)
    {
        State.StackPointer--;
        bus.WriteMemory(State.StackPointer, (byte)(value >> 8));
        State.StackPointer--;
        bus.WriteMemory(State.StackPointer, (byte)value);
    }

    private ushort Pop()
    {
        var lowByte = bus.ReadMemory(State.StackPointer);
        State.StackPointer++;
        var highByte = bus.ReadMemory(State.StackPointer);
        State.StackPointer++;
        return (ushort)(lowByte | (highByte << 8));
    }

    private void IncrementRefresh()
    {
        State.Refresh = (byte)((State.Refresh & 0x80) | ((State.Refresh + 1) & 0x7f));
    }

    private bool HasEvenParity(int value)
    {
        value ^= value >> 4;
        value ^= value >> 2;
        value ^= value >> 1;
        return (value & 1) == 0;
    }

    private ushort IndexPair
    {
        get => indexPrefix switch
        {
            0xdd => State.IndexX,
            0xfd => State.IndexY,
            _ => State.RegisterHl
        };
        set
        {
            switch (indexPrefix)
            {
                case 0xdd: State.IndexX = value; break;
                case 0xfd: State.IndexY = value; break;
                default: State.RegisterHl = value; break;
            }
        }
    }

    private ushort DisplacedAddress()
    {
        var displacement = (sbyte)FetchByte();
        State.Memptr = (ushort)(IndexPair + displacement);
        return State.Memptr;
    }

    private ushort OperandAddress()
    {
        if (indexPrefix != 0)
        {
            return DisplacedAddress();
        }

        return State.RegisterHl;
    }

    private byte ReadRegister(int registerCode, bool useIndex = true)
    {
        return registerCode switch
        {
            0 => State.RegisterB,
            1 => State.RegisterC,
            2 => State.RegisterD,
            3 => State.RegisterE,
            4 when useIndex => (byte)(IndexPair >> 8),
            4 => State.RegisterH,
            5 when useIndex => (byte)IndexPair,
            5 => State.RegisterL,
            7 => State.Accumulator,
            _ => throw new ArgumentOutOfRangeException(nameof(registerCode))
        };
    }

    private void WriteRegister(int registerCode, byte value, bool useIndex = true)
    {
        switch (registerCode)
        {
            case 0: State.RegisterB = value; break;
            case 1: State.RegisterC = value; break;
            case 2: State.RegisterD = value; break;
            case 3: State.RegisterE = value; break;
            case 4 when useIndex: IndexPair = (ushort)((IndexPair & 0xff) | (value << 8)); break;
            case 4: State.RegisterH = value; break;
            case 5 when useIndex: IndexPair = (ushort)((IndexPair & 0xff00) | value); break;
            case 5: State.RegisterL = value; break;
            case 7: State.Accumulator = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(registerCode));
        }
    }

    private ushort ReadPair(int pairCode, bool accumulatorPair = false)
    {
        return pairCode switch
        {
            0 => State.RegisterBc,
            1 => State.RegisterDe,
            2 => IndexPair,
            3 when accumulatorPair => State.AccumulatorFlags,
            _ => State.StackPointer
        };
    }

    private void WritePair(int pairCode, ushort value, bool accumulatorPair = false)
    {
        switch (pairCode)
        {
            case 0: State.RegisterBc = value; break;
            case 1: State.RegisterDe = value; break;
            case 2: IndexPair = value; break;
            case 3 when accumulatorPair: State.AccumulatorFlags = value; break;
            default: State.StackPointer = value; break;
        }
    }

    private bool Condition(int conditionCode)
    {
        return conditionCode switch
        {
            0 => (State.Flags & Zero) == 0,
            1 => (State.Flags & Zero) != 0,
            2 => (State.Flags & Carry) == 0,
            3 => (State.Flags & Carry) != 0,
            4 => (State.Flags & ParityOverflow) == 0,
            5 => (State.Flags & ParityOverflow) != 0,
            6 => (State.Flags & Sign) == 0,
            _ => (State.Flags & Sign) != 0
        };
    }
}
