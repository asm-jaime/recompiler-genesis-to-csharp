namespace GenesisRecompiler.Reference;

public sealed partial class M68000Processor
{
    private readonly IM68000Bus bus;
    private readonly Action[] dispatch = new Action[65536];
    private readonly OpcodeOperands[] operands = new OpcodeOperands[65536];
    private OpcodeOperands decoded;
    private readonly uint[] data = new uint[8];
    private readonly uint[] address = new uint[7];
    private uint userStack;
    private uint supervisorStack;
    private ushort status;
    private uint programCounter;
    private ushort opcode;
    private uint instructionAddress;
    private int cycles;
    private int interruptLevel;
    private bool pendingLevelSeven;
    private int lastExceptionVector;
    private bool stopped;
    private bool halted;
    private bool pendingTrace;
    private uint faultAddress;
    private uint faultReturnAddress;
    private bool faultWrite;
    private bool faultInstruction;
    private bool programSpaceOperand;
    private ushort faultOpcode;
    private readonly AddressFault addressFault = new();

    public M68000Processor(IM68000Bus bus)
    {
        this.bus = bus;
        Action[] groups =
        [
            Immediate, Move, Move, Move, Miscellaneous, Quick, Branch, MoveQuick,
            Arithmetic, Arithmetic, Illegal, Arithmetic, Arithmetic, Arithmetic, Shift, Illegal,
            MovePeripheral, Bit, ImmediateStatus, ExtendArithmetic, DecimalArithmetic,
            ComparePostincrement, Exchange, AddressArithmetic, MultiplyDivide,
            Trap, MoveUserStack, Link, Unlink, SystemInstruction, Jump, LoadEffectiveAddress,
            Check, Swap, Extend, MoveMultiple, PushEffectiveAddress, MoveStatus, MoveData, MoveAddress,
            TestAndSet
        ];
        for (var instruction = 0; instruction < dispatch.Length; instruction++)
        {
            operands[instruction] = DecodeOperands(instruction);
            if (IsValidOpcode(instruction))
            {
                dispatch[instruction] = groups[(int)DecodeHandler(instruction)];
            }
            else
            {
                dispatch[instruction] = groups[(int)OpcodeHandler.Illegal];
            }
        }
    }

    public ushort[] Prefetch { get; } = new ushort[2];
    public Action<uint>? InstructionExecuting { get; set; }
    public Action<int, uint, uint>? InterruptEntered { get; set; }
    public uint ProgramCounter => programCounter - 4;
    public uint SupervisorStackPointer => supervisorStack;
    internal void SetDataRegister(int index, uint value) => data[index] = value;
    public bool Stopped => stopped;
    public bool Halted => halted;
    private bool Supervisor => (status & 0x2000) != 0;
    private uint Stack
    {
        get
        {
            if (Supervisor)
            {
                return supervisorStack;
            }
            return userStack;
        }
        set
        {
            if (Supervisor)
            {
                supervisorStack = value;
            }
            else
            {
                userStack = value;
            }
        }
    }

    public void Load(ReadOnlySpan<uint> registers, ReadOnlySpan<ushort> prefetch)
    {
        registers[..8].CopyTo(data);
        registers.Slice(8, 7).CopyTo(address);
        userStack = registers[15];
        supervisorStack = registers[16];
        status = (ushort)registers[17];
        programCounter = registers[18];
        prefetch.CopyTo(Prefetch);
        stopped = false;
        halted = false;
        interruptLevel = 0;
        pendingLevelSeven = false;
        pendingTrace = false;
    }

    public uint[] Snapshot()
    {
        var registers = new uint[19];
        data.CopyTo(registers, 0);
        address.CopyTo(registers, 8);
        registers[15] = userStack;
        registers[16] = supervisorStack;
        registers[17] = status;
        registers[18] = programCounter;
        return registers;
    }

    public void RaiseInterrupt(int level)
    {
        if (level is < 0 or > 7)
        {
            throw new ArgumentOutOfRangeException(nameof(level));
        }
        if (level == 7 && interruptLevel != 7)
        {
            pendingLevelSeven = true;
        }
        interruptLevel = level;
    }

    public void Reset()
    {
        status = 0x2700;
        stopped = false;
        halted = false;
        pendingTrace = false;
        interruptLevel = 0;
        pendingLevelSeven = false;
        try
        {
            supervisorStack = ReadLong(0, true);
            Refill(ReadLong(4, true));
        }
        catch (AddressFault)
        {
            halted = true;
        }
    }

    public void Halt()
    {
        halted = true;
    }

    public int Step()
    {
        cycles = 0;
        if (halted)
        {
            return 4;
        }
        instructionAddress = programCounter - 4;
        if (stopped)
        {
            instructionAddress = programCounter;
        }
        lastExceptionVector = -1;
        faultReturnAddress = instructionAddress + 2;
        faultOpcode = Prefetch[0];
        programSpaceOperand = false;
        try
        {
            if (pendingTrace)
            {
                pendingTrace = false;
                stopped = false;
                Exception(9, instructionAddress);
                return cycles;
            }
            if (pendingLevelSeven || interruptLevel > ((status >> 8) & 7))
            {
                var level = interruptLevel;
                if (pendingLevelSeven)
                {
                    level = 7;
                }
                pendingLevelSeven = false;
                stopped = false;
                bus.AcknowledgeInterrupt(level);
                Exception(24 + level, instructionAddress);
                status = (ushort)((status & 0xF8FF) | (level << 8));
                InterruptEntered?.Invoke(level, instructionAddress, ProgramCounter);
                return 44;
            }
            if (stopped)
            {
                return 4;
            }
            InstructionExecuting?.Invoke(instructionAddress);
            var trace = (status & 0x8000) != 0;
            opcode = Prefetch[0];
            decoded = operands[opcode];
            dispatch[opcode]();
            if (trace && lastExceptionVector is -1 or 5 or 6 or 7 or >= 32)
            {
                pendingTrace = true;
            }
        }
        catch (AddressFault)
        {
            try
            {
                AddressException();
            }
            catch (AddressFault)
            {
                halted = true;
            }
        }
        return cycles;
    }

    private ushort NextWord()
    {
        var value = Prefetch[0];
        Prefetch[0] = Prefetch[1];
        Prefetch[1] = ReadWord(programCounter, true);
        programCounter += 2;
        return value;
    }

    private void Begin()
    {
        NextWord();
    }

    private uint NextLong()
    {
        var upper = NextWord();
        return ((uint)upper << 16) | NextWord();
    }

    private void Refill(uint target)
    {
        programCounter = target;
        Prefetch[0] = ReadWord(programCounter, true);
        programCounter += 2;
        Prefetch[1] = ReadWord(programCounter, true);
        programCounter += 2;
    }

    private uint GetAddress(int register)
    {
        if (register == 7)
        {
            return Stack;
        }
        return address[register];
    }

    private void SetAddress(int register, uint value)
    {
        if (register == 7)
        {
            Stack = value;
        }
        else
        {
            address[register] = value;
        }
    }

    private ushort ReadWord(uint location, bool instruction = false)
    {
        if ((location & 1) != 0)
        {
            Fault(location, false, instruction);
        }
        cycles += 4;
        var kind = M68000AccessKind.Read;
        if (instruction)
        {
            kind = M68000AccessKind.InstructionFetch;
        }
        return bus.ReadWord(location & 0xFFFFFF, kind, Supervisor);
    }

    private uint ReadLong(uint location, bool instruction = false)
    {
        var upper = ReadWord(location, instruction);
        return ((uint)upper << 16) | ReadWord(location + 2, instruction);
    }

    private uint Read(uint location, int size)
    {
        if (size == 1)
        {
            cycles += 4;
            return bus.ReadByte(location & 0xFFFFFF, M68000AccessKind.Read, Supervisor);
        }
        if (size == 2)
        {
            return ReadWord(location);
        }
        return ReadLong(location);
    }

    private void Write(uint location, int size, uint value)
    {
        if (size == 1)
        {
            cycles += 4;
            bus.WriteByte(location & 0xFFFFFF, (byte)value, M68000AccessKind.Write, Supervisor);
            return;
        }
        if ((location & 1) != 0)
        {
            Fault(location, true, false);
        }
        cycles += 4;
        if (size == 2)
        {
            bus.WriteWord(location & 0xFFFFFF, (ushort)value, M68000AccessKind.Write, Supervisor);
            return;
        }
        bus.WriteWord(location & 0xFFFFFF, (ushort)(value >> 16), M68000AccessKind.Write, Supervisor);
        cycles += 4;
        bus.WriteWord((location + 2) & 0xFFFFFF, (ushort)value, M68000AccessKind.Write, Supervisor);
    }

    private void Fault(uint location, bool write, bool instruction)
    {
        faultAddress = location;
        faultWrite = write;
        faultInstruction = instruction;
        throw addressFault;
    }

    private void PushWord(ushort value)
    {
        Stack -= 2;
        Write(Stack, 2, value);
    }

    private void PushLong(uint value)
    {
        Stack -= 4;
        Write(Stack, 4, value);
    }

    private ushort PopWord()
    {
        var value = ReadWord(Stack);
        Stack += 2;
        return value;
    }

    private uint PopLong()
    {
        var value = ReadLong(Stack);
        Stack += 4;
        return value;
    }

    private void Exception(int vector, uint returnAddress)
    {
        lastExceptionVector = vector;
        var savedStatus = status;
        status = (ushort)((status | 0x2000) & 0x7FFF);
        PushLong(returnAddress);
        PushWord(savedStatus);
        Refill(ReadLong((uint)vector * 4));
        cycles += 6;
    }

    private void AddressException()
    {
        var savedStatus = status;
        uint function = 1;
        if (Supervisor)
        {
            function |= 4;
        }
        if (faultInstruction || programSpaceOperand)
        {
            function++;
        }
        if (faultWrite is false)
        {
            function |= 16;
        }
        status = (ushort)((status | 0x2000) & 0x7FFF);
        PushLong(faultReturnAddress);
        PushWord(savedStatus);
        PushWord(faultOpcode);
        PushLong(faultAddress);
        PushWord((ushort)(((uint)faultOpcode & 0xFFE0) | function));
        Refill(ReadLong(12));
        cycles += 10;
        if (faultInstruction)
        {
            cycles += 4;
        }
    }

    private bool Privileged()
    {
        if (Supervisor)
        {
            return true;
        }
        Exception(8, instructionAddress);
        return false;
    }

    private void Illegal()
    {
        var vector = (decoded.Group) switch { 10 => 10, 15 => 11, _ => 4 };
        Exception(vector, instructionAddress);
    }

    private int OperandSize()
    {
        return decoded.Size;
    }

    private uint Mask(int size)
    {
        return size switch { 1 => 0xFF, 2 => 0xFFFF, _ => 0xFFFFFFFF };
    }

    private uint Sign(int size)
    {
        return size switch { 1 => 0x80, 2 => 0x8000, _ => 0x80000000 };
    }

    private uint SignedWord(uint value)
    {
        return unchecked((uint)(short)value);
    }

    private void SetData(int register, int size, uint value)
    {
        var mask = Mask(size);
        data[register] = (data[register] & ~mask) | (value & mask);
    }

    private void LogicFlags(uint value, int size)
    {
        status &= 0xFFF0;
        value &= Mask(size);
        if (value == 0)
        {
            status |= 4;
        }
        if ((value & Sign(size)) != 0)
        {
            status |= 8;
        }
    }

    private uint Calculate(uint source, uint destination, int size, bool subtract, bool extend = false, bool compare = false)
    {
        var mask = Mask(size);
        var sign = Sign(size);
        source &= mask;
        destination &= mask;
        uint carryIn = 0;
        if (extend && (status & 16) != 0)
        {
            carryIn = 1;
        }
        ulong wide;
        bool overflow;
        bool carry;
        if (subtract)
        {
            wide = unchecked((ulong)destination - source - carryIn);
            carry = (ulong)source + carryIn > destination;
            overflow = ((destination ^ source) & (destination ^ (uint)wide) & sign) != 0;
        }
        else
        {
            wide = (ulong)destination + source + carryIn;
            carry = wide > mask;
            overflow = (~(destination ^ source) & (destination ^ (uint)wide) & sign) != 0;
        }
        var oldZero = status & 4;
        LogicFlags((uint)wide, size);
        if (extend && oldZero == 0)
        {
            status &= 0xFFFB;
        }
        if (overflow)
        {
            status |= 2;
        }
        if (compare is false)
        {
            status &= 0xFFEF;
        }
        if (carry)
        {
            status |= 1;
            if (compare is false)
            {
                status |= 16;
            }
        }
        return (uint)wide & mask;
    }

    private bool Condition(int condition)
    {
        var carry = (status & 1) != 0;
        var overflow = (status & 2) != 0;
        var zero = (status & 4) != 0;
        var negative = (status & 8) != 0;
        return condition switch
        {
            0 => true, 1 => false, 2 => carry is false && zero is false,
            3 => carry || zero, 4 => carry is false, 5 => carry,
            6 => zero is false, 7 => zero, 8 => overflow is false, 9 => overflow,
            10 => negative is false, 11 => negative, 12 => negative == overflow,
            13 => negative != overflow, 14 => zero is false && negative == overflow,
            _ => zero || negative != overflow
        };
    }

    private sealed class AddressFault : System.Exception
    {
    }
}
