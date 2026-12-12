using GenesisRecompiler.Runtime.Video;

namespace GenesisRecompiler.Runtime;

public enum RecompiledSize
{
    Byte = 1,
    Word = 2,
    Long = 4,
}

public enum RecompiledLocationKind
{
    DataRegister,
    AddressRegister,
    Memory,
    Immediate,
}

public enum RecompiledCondition
{
    True,
    False,
    Higher,
    LowerOrSame,
    CarryClear,
    CarrySet,
    NotEqual,
    Equal,
    OverflowClear,
    OverflowSet,
    Plus,
    Minus,
    GreaterOrEqual,
    LessThan,
    GreaterThan,
    LessOrEqual,
}

public enum RecompiledShift
{
    Arithmetic,
    Logical,
    RotateExtend,
    Rotate,
}

public enum RecompiledBitOperation
{
    Test,
    Change,
    Clear,
    Set,
}

public readonly record struct RecompiledLocation(RecompiledLocationKind Kind, int Register, uint Address);

public sealed class RecompiledMachine
{
    private const ushort CarryFlag = 1;
    private const ushort OverflowFlag = 2;
    private const ushort ZeroFlag = 4;
    private const ushort NegativeFlag = 8;
    private const ushort ExtendFlag = 16;
    private const ushort SupervisorFlag = 0x2000;
    private const ushort TraceFlag = 0x8000;
    private const ushort DefinedStatusBits = 0xA71F;
    private const ushort ReturnFromExceptionOpcode = 0x4E73;

    private readonly IRecompiledMemory memory;
    private uint resumeAddress;
    private bool pendingTrace;

    public RecompiledMachine(IRecompiledMemory memory)
    {
        this.memory = memory;
    }

    public uint[] DataRegisters { get; } = new uint[8];

    public uint[] AddressRegisters { get; } = new uint[8];

    public ushort Status { get; set; }

    public uint ReturnedTo { get; private set; }

    public IRecompiledExternalRoutines? ExternalRoutines { get; init; }

    public IRecompiledDevices? Devices { get; init; }

    public IRecompiledVideo? Video { get; init; }

    public uint UserStackPointer { get; set; }

    public uint ProgramCounter { get; private set; }

    public void Instruction(uint address)
    {
        ProgramCounter = address;
        Devices?.Instruction(this, address);
        ProgramCounter = address;
    }

    public void Instruction(uint address, IRecompiledProgram program)
    {
        if (pendingTrace)
        {
            pendingTrace = false;
            program.Call(EnterException(9, address));
            RequireReturn(address);
        }

        Instruction(address);
        pendingTrace = (Status & TraceFlag) != 0;
    }

    public uint EnterException(int vector, uint returnAddress)
    {
        PushExceptionFrame(returnAddress);
        return ExceptionHandler(vector);
    }

    public uint ReadAddressError(uint target, ushort opcode, uint returnAddress, bool programSpace)
    {
        pendingTrace = false;
        const uint readFlag = 0x10;
        var functionCode = 1u;
        if (programSpace)
        {
            functionCode = 2;
        }

        if ((Status & SupervisorFlag) != 0)
        {
            functionCode |= 4;
        }

        PushExceptionFrame(returnAddress);
        PushWord(opcode);
        PushLong(target);
        PushWord((uint)(opcode & 0xFFE0) | readFlag | functionCode);
        return ExceptionHandler(3);
    }

    public void ReturnFromException()
    {
        if ((Status & SupervisorFlag) == 0)
        {
            pendingTrace = false;
            ReturnedTo = EnterException(8, ProgramCounter);
            return;
        }

        var status = PopWord();
        var target = PopLong();
        SetStatus((ushort)status);
        if ((target & 1) != 0)
        {
            ReturnedTo = ReadAddressError(target, ReturnFromExceptionOpcode, ProgramCounter + 2, true);
            return;
        }

        ReturnedTo = target;
    }

    public uint InstructionAddress(uint target)
    {
        if ((target & 1) != 0)
        {
            throw new RecompiledAddressError($"Jump to the odd address {target & 0xFFFFFF:X6} raises an address error");
        }

        return target;
    }

    public void MoveToUserStack(int register)
    {
        RequireSupervisor("MOVE to USP");
        UserStackPointer = AddressRegisters[register];
    }

    public void MoveFromUserStack(int register)
    {
        RequireSupervisor("MOVE from USP");
        AddressRegisters[register] = UserStackPointer;
    }

    public RecompiledLocation Data(int register)
    {
        return new RecompiledLocation(RecompiledLocationKind.DataRegister, register, DataRegisters[register]);
    }

    public RecompiledLocation Address(int register)
    {
        return new RecompiledLocation(RecompiledLocationKind.AddressRegister, register, AddressRegisters[register]);
    }

    public RecompiledLocation Indirect(int register)
    {
        return Memory(AddressRegisters[register]);
    }

    public RecompiledLocation PostIncrement(int register, RecompiledSize size)
    {
        var location = Memory(AddressRegisters[register]);
        AddressRegisters[register] += Step(register, size);
        return location;
    }

    public RecompiledLocation PreDecrement(int register, RecompiledSize size)
    {
        AddressRegisters[register] -= Step(register, size);
        return Memory(AddressRegisters[register]);
    }

    public RecompiledLocation Displacement(int register, int displacement)
    {
        return Memory(unchecked(AddressRegisters[register] + (uint)displacement));
    }

    public RecompiledLocation Indexed(int register, int displacement, int indexRegister, bool longIndex)
    {
        return Memory(unchecked(AddressRegisters[register] + (uint)displacement + Index(indexRegister, longIndex)));
    }

    public RecompiledLocation ProgramIndexed(uint baseAddress, int indexRegister, bool longIndex)
    {
        return Memory(unchecked(baseAddress + Index(indexRegister, longIndex)));
    }

    public RecompiledLocation Absolute(uint address)
    {
        return Memory(address);
    }

    public RecompiledLocation Immediate(uint value)
    {
        return new RecompiledLocation(RecompiledLocationKind.Immediate, 0, value);
    }

    public uint Read(RecompiledLocation location, RecompiledSize size)
    {
        return location.Kind switch
        {
            RecompiledLocationKind.Memory => ReadMemory(location.Address, size),
            _ => location.Address & Mask(size),
        };
    }

    public void Write(RecompiledLocation location, RecompiledSize size, uint value)
    {
        switch (location.Kind)
        {
            case RecompiledLocationKind.DataRegister:
                DataRegisters[location.Register] = (DataRegisters[location.Register] & ~Mask(size)) | (value & Mask(size));
                break;
            case RecompiledLocationKind.AddressRegister:
                AddressRegisters[location.Register] = value;
                break;
            case RecompiledLocationKind.Memory:
                WriteMemory(location.Address, size, value);
                break;
            default:
                throw new NotSupportedException("Recompiled write to an immediate operand");
        }
    }

    public void Move(RecompiledSize size, RecompiledLocation source, RecompiledLocation destination)
    {
        var value = Read(source, size);
        LogicFlags(value, size);
        Write(destination, size, value);
    }

    public void MovePeripheral(RecompiledSize size, RecompiledLocation source, RecompiledLocation destination)
    {
        if (source.Kind == RecompiledLocationKind.Memory)
        {
            uint value = 0;
            for (var index = 0u; index < (uint)size; index++)
            {
                value = (value << 8) | ReadMemory(source.Address + index * 2, RecompiledSize.Byte);
            }

            Write(destination, size, value);
            return;
        }

        var address = destination.Address;
        var data = Read(source, size);
        for (var shift = ((int)size - 1) * 8; shift >= 0; shift -= 8)
        {
            WriteMemory(address, RecompiledSize.Byte, (byte)(data >> shift));
            address += 2;
        }
    }

    public void SelectFmRegister(int part, RecompiledLocation source, RecompiledLocation? destination = null)
    {
        WriteSound(SoundPorts.FmAddress + (uint)part * 2, source, destination);
    }

    public void SetFmRegister(int part, RecompiledLocation source, RecompiledLocation? destination = null)
    {
        WriteSound(SoundPorts.FmData + (uint)part * 2, source, destination);
    }

    public void WritePsg(RecompiledLocation source, RecompiledLocation? destination = null)
    {
        WriteSound(SoundPorts.Psg, source, destination);
    }

    private void WriteSound(uint address, RecompiledLocation source, RecompiledLocation? destination)
    {
        var value = (byte)Read(source, RecompiledSize.Byte);
        LogicFlags(value, RecompiledSize.Byte);
        if (Devices is not IRecompiledSound sound || (destination is { } port && IsPort(port, address) is false))
        {
            Write(destination ?? Absolute(address), RecompiledSize.Byte, value);
            return;
        }

        if (address == SoundPorts.Psg)
        {
            sound.WritePsg(value);
            return;
        }
        sound.WriteFm((int)(address - SoundPorts.FmAddress), value);
    }

    public void SetVideoRegister(VideoRegister register, int value)
    {
        SetVideoRegister(register, value, Absolute(VideoPorts.Control));
    }

    public void SetVideoRegister(VideoRegister register, int value, RecompiledLocation port)
    {
        var word = 0x8000u | ((uint)register << 8) | ((uint)value & 0xFF);
        if (Video is null || IsPort(port, VideoPorts.Control) is false)
        {
            Move(RecompiledSize.Word, Immediate(word), port);
            return;
        }

        LogicFlags(word, RecompiledSize.Word);
        Video.SetVideoRegister(register, (byte)value);
    }

    public void SetVideoAddress(VideoAccess access, int address)
    {
        SetVideoAddress(access, address, Absolute(VideoPorts.Control));
    }

    public void SetVideoAddress(VideoAccess access, int address, RecompiledLocation port)
    {
        var code = (uint)access;
        var command = ((code & 3) << 30) | ((uint)(address & 0x3FFF) << 16) | ((code >> 2) << 4) | (((uint)address >> 14) & 3);
        if (Video is null || IsPort(port, VideoPorts.Control) is false)
        {
            Move(RecompiledSize.Long, Immediate(command), port);
            return;
        }

        LogicFlags(command, RecompiledSize.Long);
        Video.SetVideoAddress(access, address);
    }

    public void WriteVideoData(RecompiledSize size, RecompiledLocation source)
    {
        WriteVideoData(size, source, Absolute(VideoPorts.Data));
    }

    public void WriteVideoData(RecompiledSize size, RecompiledLocation source, RecompiledLocation port)
    {
        var value = Read(source, size);
        LogicFlags(value, size);
        if (Video is null || size == RecompiledSize.Byte || IsPort(port, VideoPorts.Data) is false)
        {
            Write(port, size, value);
            return;
        }

        Video.WriteVideoData(size, value);
    }

    public void MoveAddress(RecompiledSize size, RecompiledLocation source, int register)
    {
        AddressRegisters[register] = Widen(Read(source, size), size);
    }

    public void MoveQuick(int value, int register)
    {
        DataRegisters[register] = unchecked((uint)value);
        LogicFlags(DataRegisters[register], RecompiledSize.Long);
    }

    public void LoadEffectiveAddress(RecompiledLocation location, int register)
    {
        AddressRegisters[register] = location.Address;
    }

    public void PushEffectiveAddress(RecompiledLocation location)
    {
        PushLong(location.Address);
    }

    public void Add(RecompiledSize size, RecompiledLocation source, RecompiledLocation destination)
    {
        var value = Read(source, size);
        Write(destination, size, Calculate(value, Read(destination, size), size, false, false, false));
    }

    public void Subtract(RecompiledSize size, RecompiledLocation source, RecompiledLocation destination)
    {
        var value = Read(source, size);
        Write(destination, size, Calculate(value, Read(destination, size), size, true, false, false));
    }

    public void AddExtended(RecompiledSize size, RecompiledLocation source, RecompiledLocation destination)
    {
        var value = Read(source, size);
        Write(destination, size, Calculate(value, Read(destination, size), size, false, true, false));
    }

    public void SubtractExtended(RecompiledSize size, RecompiledLocation source, RecompiledLocation destination)
    {
        var value = Read(source, size);
        Write(destination, size, Calculate(value, Read(destination, size), size, true, true, false));
    }

    public void AddDecimal(RecompiledLocation source, RecompiledLocation destination)
    {
        var addend = (int)Read(source, RecompiledSize.Byte);
        var original = (int)Read(destination, RecompiledSize.Byte);
        var extend = (Status & ExtendFlag) >> 4;
        var binary = original + addend + extend;
        var result = binary;
        if ((original & 15) + (addend & 15) + extend > 9)
        {
            result += 6;
        }

        var carry = result >= 0xA0;
        if (carry)
        {
            result += 0x60;
        }

        WriteDecimal(destination, result, carry, (~binary & result & 0x80) != 0);
    }

    public void SubtractDecimal(RecompiledLocation source, RecompiledLocation destination)
    {
        var subtrahend = (int)Read(source, RecompiledSize.Byte);
        var original = (int)Read(destination, RecompiledSize.Byte);
        SubtractDecimal(original, subtrahend, destination);
    }

    public void NegateDecimal(RecompiledLocation destination)
    {
        SubtractDecimal(0, (int)Read(destination, RecompiledSize.Byte), destination);
    }

    public bool OutsideBounds(RecompiledLocation bound, int register)
    {
        var maximum = (short)Read(bound, RecompiledSize.Word);
        var value = (short)DataRegisters[register];
        Status &= 0xFFF0;
        if (value < 0)
        {
            Status |= NegativeFlag;
            return true;
        }

        return value > maximum;
    }

    public void Compare(RecompiledSize size, RecompiledLocation source, RecompiledLocation destination)
    {
        var value = Read(source, size);
        Calculate(value, Read(destination, size), size, true, false, true);
    }

    public void AddAddress(RecompiledSize size, RecompiledLocation source, int register)
    {
        AddressRegisters[register] = unchecked(AddressRegisters[register] + Widen(Read(source, size), size));
    }

    public void SubtractAddress(RecompiledSize size, RecompiledLocation source, int register)
    {
        AddressRegisters[register] = unchecked(AddressRegisters[register] - Widen(Read(source, size), size));
    }

    public void CompareAddress(RecompiledSize size, RecompiledLocation source, int register)
    {
        Calculate(Widen(Read(source, size), size), AddressRegisters[register], RecompiledSize.Long, true, false, true);
    }

    public void And(RecompiledSize size, RecompiledLocation source, RecompiledLocation destination)
    {
        var value = Read(source, size) & Read(destination, size);
        LogicFlags(value, size);
        Write(destination, size, value);
    }

    public void Or(RecompiledSize size, RecompiledLocation source, RecompiledLocation destination)
    {
        var value = Read(source, size) | Read(destination, size);
        LogicFlags(value, size);
        Write(destination, size, value);
    }

    public void ExclusiveOr(RecompiledSize size, RecompiledLocation source, RecompiledLocation destination)
    {
        var value = Read(source, size) ^ Read(destination, size);
        LogicFlags(value, size);
        Write(destination, size, value);
    }

    public void Clear(RecompiledSize size, RecompiledLocation destination)
    {
        LogicFlags(0, size);
        Write(destination, size, 0);
    }

    public void Test(RecompiledSize size, RecompiledLocation location)
    {
        LogicFlags(Read(location, size), size);
    }

    public void Negate(RecompiledSize size, RecompiledLocation destination)
    {
        Write(destination, size, Calculate(Read(destination, size), 0, size, true, false, false));
    }

    public void NegateExtended(RecompiledSize size, RecompiledLocation destination)
    {
        Write(destination, size, Calculate(Read(destination, size), 0, size, true, true, false));
    }

    public void Not(RecompiledSize size, RecompiledLocation destination)
    {
        var value = ~Read(destination, size) & Mask(size);
        LogicFlags(value, size);
        Write(destination, size, value);
    }

    public void Extend(RecompiledSize size, int register)
    {
        var value = unchecked((uint)(sbyte)DataRegisters[register]);
        if (size == RecompiledSize.Long)
        {
            value = unchecked((uint)(short)DataRegisters[register]);
        }

        Write(Data(register), size, value);
        LogicFlags(value, size);
    }

    public void Swap(int register)
    {
        DataRegisters[register] = (DataRegisters[register] << 16) | (DataRegisters[register] >> 16);
        LogicFlags(DataRegisters[register], RecompiledSize.Long);
    }

    public void Exchange(int first, int second)
    {
        var original = Register(first);
        SetRegister(first, Register(second));
        SetRegister(second, original);
    }

    public void TestAndSet(RecompiledLocation destination)
    {
        var value = Read(destination, RecompiledSize.Byte);
        LogicFlags(value, RecompiledSize.Byte);
        Write(destination, RecompiledSize.Byte, value | 0x80);
    }

    public void Shift(RecompiledShift operation, bool left, RecompiledSize size, int count, RecompiledLocation destination)
    {
        var value = Read(destination, size);
        var sign = Sign(size);
        var mask = Mask(size);
        var extend = (Status & ExtendFlag) != 0;
        var carry = false;
        var overflow = false;
        if (operation == RecompiledShift.RotateExtend)
        {
            carry = extend;
        }

        for (var index = 0; index < count; index++)
        {
            var previous = value;
            if (left)
            {
                carry = (value & sign) != 0;
                value = (value << 1) & mask;
                if ((operation == RecompiledShift.RotateExtend && extend) || (operation == RecompiledShift.Rotate && carry))
                {
                    value |= 1;
                }
            }
            else
            {
                carry = (value & 1) != 0;
                value >>= 1;
                if ((operation == RecompiledShift.Arithmetic && (previous & sign) != 0)
                    || (operation == RecompiledShift.RotateExtend && extend)
                    || (operation == RecompiledShift.Rotate && carry))
                {
                    value |= sign;
                }
            }

            if (operation == RecompiledShift.Arithmetic && ((previous ^ value) & sign) != 0)
            {
                overflow = true;
            }

            if (operation != RecompiledShift.Rotate)
            {
                extend = carry;
            }
        }

        LogicFlags(value, size);
        if (operation != RecompiledShift.Rotate && count != 0)
        {
            SetFlag(ExtendFlag, extend);
        }

        if (carry)
        {
            Status |= CarryFlag;
        }

        if (operation == RecompiledShift.Arithmetic && left && overflow)
        {
            Status |= OverflowFlag;
        }

        Write(destination, size, value);
    }

    public int ShiftCount(int register)
    {
        return (int)(DataRegisters[register] & 63);
    }

    public void Bit(RecompiledBitOperation operation, uint bitNumber, RecompiledLocation destination)
    {
        var size = RecompiledSize.Byte;
        if (destination.Kind == RecompiledLocationKind.DataRegister)
        {
            size = RecompiledSize.Long;
        }

        var value = Read(destination, size);
        var bitMask = 1u << (int)(bitNumber & (uint)((int)size * 8 - 1));
        SetFlag(ZeroFlag, (value & bitMask) == 0);
        var result = operation switch
        {
            RecompiledBitOperation.Change => value ^ bitMask,
            RecompiledBitOperation.Clear => value & ~bitMask,
            RecompiledBitOperation.Set => value | bitMask,
            _ => value,
        };
        if (operation != RecompiledBitOperation.Test)
        {
            Write(destination, size, result);
        }
    }

    public void MultiplyUnsigned(RecompiledLocation source, int register)
    {
        var result = Read(source, RecompiledSize.Word) * (ushort)DataRegisters[register];
        DataRegisters[register] = result;
        LogicFlags(result, RecompiledSize.Long);
    }

    public void MultiplySigned(RecompiledLocation source, int register)
    {
        var result = unchecked((uint)((short)Read(source, RecompiledSize.Word) * (short)DataRegisters[register]));
        DataRegisters[register] = result;
        LogicFlags(result, RecompiledSize.Long);
    }

    public void DivideUnsigned(RecompiledLocation source, int register)
    {
        var divisor = Read(source, RecompiledSize.Word);
        if (divisor == 0)
        {
            throw new NotSupportedException("Recompiled division by zero raises the 68000 zero-divide trap");
        }

        var dividend = DataRegisters[register];
        Status &= 0xFFF0;
        var quotient = dividend / divisor;
        if (quotient > 0xFFFF)
        {
            Status |= NegativeFlag | OverflowFlag;
            return;
        }

        DataRegisters[register] = ((dividend % divisor) << 16) | quotient;
        LogicFlags(quotient, RecompiledSize.Word);
    }

    public void DivideSigned(RecompiledLocation source, int register)
    {
        var divisor = (short)Read(source, RecompiledSize.Word);
        if (divisor == 0)
        {
            throw new NotSupportedException("Recompiled division by zero raises the 68000 zero-divide trap");
        }

        var dividend = (int)DataRegisters[register];
        Status &= 0xFFF0;
        var quotient = (long)dividend / divisor;
        var remainder = (long)dividend % divisor;
        if (quotient is < short.MinValue or > short.MaxValue)
        {
            Status |= NegativeFlag | OverflowFlag;
            return;
        }

        DataRegisters[register] = ((uint)(ushort)remainder << 16) | (ushort)quotient;
        LogicFlags((uint)quotient, RecompiledSize.Word);
    }

    public bool Condition(RecompiledCondition condition)
    {
        var carry = (Status & CarryFlag) != 0;
        var overflow = (Status & OverflowFlag) != 0;
        var zero = (Status & ZeroFlag) != 0;
        var negative = (Status & NegativeFlag) != 0;
        return condition switch
        {
            RecompiledCondition.True => true,
            RecompiledCondition.False => false,
            RecompiledCondition.Higher => carry is false && zero is false,
            RecompiledCondition.LowerOrSame => carry || zero,
            RecompiledCondition.CarryClear => carry is false,
            RecompiledCondition.CarrySet => carry,
            RecompiledCondition.NotEqual => zero is false,
            RecompiledCondition.Equal => zero,
            RecompiledCondition.OverflowClear => overflow is false,
            RecompiledCondition.OverflowSet => overflow,
            RecompiledCondition.Plus => negative is false,
            RecompiledCondition.Minus => negative,
            RecompiledCondition.GreaterOrEqual => negative == overflow,
            RecompiledCondition.LessThan => negative != overflow,
            RecompiledCondition.GreaterThan => zero is false && negative == overflow,
            _ => zero || negative != overflow,
        };
    }

    public bool DecrementAndBranch(RecompiledCondition condition, int register)
    {
        if (Condition(condition))
        {
            return false;
        }

        var counter = (ushort)(DataRegisters[register] - 1);
        Write(Data(register), RecompiledSize.Word, counter);
        return counter != 0xFFFF;
    }

    public void SetConditional(RecompiledCondition condition, RecompiledLocation destination)
    {
        uint value = 0;
        if (Condition(condition))
        {
            value = 0xFF;
        }

        Write(destination, RecompiledSize.Byte, value);
    }

    public void MoveFromStatus(RecompiledLocation destination)
    {
        Write(destination, RecompiledSize.Word, Status);
    }

    public void MoveToStatus(RecompiledLocation source)
    {
        RequireSupervisor("MOVE to SR");
        SetStatus((ushort)Read(source, RecompiledSize.Word));
    }

    public void MoveToConditionCodes(RecompiledLocation source)
    {
        SetStatus((ushort)(((uint)Status & 0xFF00) | (Read(source, RecompiledSize.Word) & 0xFF)));
    }

    public void OrStatus(ushort value)
    {
        RequireSupervisor("OrStatus");
        SetStatus((ushort)(Status | value));
    }

    public void AndStatus(ushort value)
    {
        RequireSupervisor("AndStatus");
        SetStatus((ushort)(Status & value));
    }

    public void ExclusiveOrStatus(ushort value)
    {
        RequireSupervisor("ExclusiveOrStatus");
        SetStatus((ushort)(Status ^ value));
    }

    public void OrConditionCodes(byte value)
    {
        SetStatus((ushort)(Status | value));
    }

    public void AndConditionCodes(byte value)
    {
        SetStatus((ushort)(Status & (value | 0xFF00)));
    }

    public void ExclusiveOrConditionCodes(byte value)
    {
        SetStatus((ushort)(Status ^ value));
    }

    public void MoveMultipleToMemory(RecompiledSize size, ushort registers, RecompiledLocation destination)
    {
        var location = destination.Address;
        for (var index = 0; index < 16; index++)
        {
            if ((registers & (1 << index)) != 0)
            {
                WriteMemory(location, size, Register(index));
                location += (uint)size;
            }
        }
    }

    public void MoveMultipleToPreDecrement(RecompiledSize size, ushort registers, int register)
    {
        var location = AddressRegisters[register];
        for (var index = 15; index >= 0; index--)
        {
            if ((registers & (1 << index)) != 0)
            {
                location -= (uint)size;
                WriteMemory(location, size, Register(index));
            }
        }

        AddressRegisters[register] = location;
    }

    public void MoveMultipleFromMemory(RecompiledSize size, ushort registers, RecompiledLocation source)
    {
        MoveMultipleFrom(size, registers, source.Address);
    }

    public void MoveMultipleFromPostIncrement(RecompiledSize size, ushort registers, int register)
    {
        AddressRegisters[register] = MoveMultipleFrom(size, registers, AddressRegisters[register]);
    }

    public void Link(int register, int displacement)
    {
        PushLong(AddressRegisters[register]);
        AddressRegisters[register] = AddressRegisters[7];
        AddressRegisters[7] = unchecked(AddressRegisters[7] + (uint)displacement);
    }

    public void Unlink(int register)
    {
        var location = AddressRegisters[register];
        var value = ReadMemory(location, RecompiledSize.Long);
        AddressRegisters[7] = location + 4;
        AddressRegisters[register] = value;
    }

    public void PushLong(uint value)
    {
        AddressRegisters[7] -= 4;
        WriteMemory(AddressRegisters[7], RecompiledSize.Long, value);
    }

    public void PushWord(uint value)
    {
        AddressRegisters[7] -= 2;
        WriteMemory(AddressRegisters[7], RecompiledSize.Word, value);
    }

    public uint PopLong()
    {
        var value = ReadMemory(AddressRegisters[7], RecompiledSize.Long);
        AddressRegisters[7] += 4;
        return value;
    }

    public uint PopWord()
    {
        var value = ReadMemory(AddressRegisters[7], RecompiledSize.Word);
        AddressRegisters[7] += 2;
        return value;
    }

    public void Return()
    {
        ReturnedTo = InstructionAddress(PopLong());
    }

    public void ReturnAndRestoreConditionCodes()
    {
        var conditionCodes = PopWord();
        SetStatus((ushort)(((uint)Status & 0xFF00) | (conditionCodes & 0xFF)));
        ReturnedTo = InstructionAddress(PopLong());
    }

    public void CallExternal(uint target)
    {
        if (ExternalRoutines is null)
        {
            throw new NotSupportedException($"Recompiled call target {target:X6} is not recompiled");
        }

        ExternalRoutines.Call(this, target);
    }

    public bool HoldsCopy(uint ramAddress, uint romAddress, uint length)
    {
        for (var offset = 0u; offset < length; offset++)
        {
            if (ReadMemory(ramAddress + offset, RecompiledSize.Byte) != ReadMemory(romAddress + offset, RecompiledSize.Byte))
            {
                return false;
            }
        }

        return true;
    }

    public void ResumeAt(uint address)
    {
        resumeAddress = address;
    }

    public uint TakeResumeAddress()
    {
        var address = resumeAddress;
        resumeAddress = 0;
        return address;
    }

    public void RequireReturn(uint expected)
    {
        if ((ReturnedTo & 0xFFFFFF) != expected)
        {
            throw new RecompiledReturnElsewhere(ReturnedTo & 0xFFFFFF, expected);
        }
    }

    public uint ReadMemory(uint address, RecompiledSize size)
    {
        return memory.Read(this, address & 0xFFFFFF, size);
    }

    public void WriteMemory(uint address, RecompiledSize size, uint value)
    {
        memory.Write(this, address & 0xFFFFFF, size, value);
    }

    private bool IsPort(RecompiledLocation location, uint port)
    {
        return location.Kind == RecompiledLocationKind.Memory && (location.Address & 0xFFFFFF) == port;
    }

    private uint MoveMultipleFrom(RecompiledSize size, ushort registers, uint location)
    {
        for (var index = 0; index < 16; index++)
        {
            if ((registers & (1 << index)) != 0)
            {
                SetRegister(index, Widen(ReadMemory(location, size), size));
                location += (uint)size;
            }
        }

        return location;
    }

    private void PushExceptionFrame(uint returnAddress)
    {
        var savedStatus = Status;
        SetStatus((ushort)((Status | SupervisorFlag) & ~TraceFlag));
        PushLong(returnAddress);
        PushWord(savedStatus);
    }

    private uint ExceptionHandler(int vector)
    {
        return InstructionAddress(ReadMemory((uint)vector * 4, RecompiledSize.Long));
    }

    private void SetStatus(ushort value)
    {
        value &= DefinedStatusBits;
        if (((value ^ Status) & SupervisorFlag) != 0)
        {
            (AddressRegisters[7], UserStackPointer) = (UserStackPointer, AddressRegisters[7]);
        }

        Status = value;
    }

    private void RequireSupervisor(string instruction)
    {
        if ((Status & SupervisorFlag) == 0)
        {
            throw new NotSupportedException($"{instruction} in user mode raises a privilege violation");
        }
    }

    private uint Register(int index)
    {
        if (index < 8)
        {
            return DataRegisters[index];
        }

        return AddressRegisters[index - 8];
    }

    private void SetRegister(int index, uint value)
    {
        if (index < 8)
        {
            DataRegisters[index] = value;
            return;
        }

        AddressRegisters[index - 8] = value;
    }

    private uint Index(int indexRegister, bool longIndex)
    {
        var value = Register(indexRegister);
        if (longIndex)
        {
            return value;
        }

        return unchecked((uint)(short)value);
    }

    private RecompiledLocation Memory(uint address)
    {
        return new RecompiledLocation(RecompiledLocationKind.Memory, 0, address);
    }

    private uint Step(int register, RecompiledSize size)
    {
        if (register == 7 && size == RecompiledSize.Byte)
        {
            return 2;
        }

        return (uint)size;
    }

    private uint Widen(uint value, RecompiledSize size)
    {
        return size switch
        {
            RecompiledSize.Byte => unchecked((uint)(sbyte)value),
            RecompiledSize.Word => unchecked((uint)(short)value),
            _ => value,
        };
    }

    private uint Calculate(uint source, uint destination, RecompiledSize size, bool subtract, bool extend, bool compare)
    {
        var mask = Mask(size);
        var sign = Sign(size);
        source &= mask;
        destination &= mask;
        uint carryIn = 0;
        if (extend && (Status & ExtendFlag) != 0)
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

        var oldZero = Status & ZeroFlag;
        LogicFlags((uint)wide, size);
        if (extend && oldZero == 0)
        {
            Status = (ushort)(Status & ~ZeroFlag);
        }

        if (overflow)
        {
            Status |= OverflowFlag;
        }

        if (compare is false)
        {
            SetFlag(ExtendFlag, carry);
        }

        if (carry)
        {
            Status |= CarryFlag;
        }

        return (uint)wide & mask;
    }

    private void SubtractDecimal(int original, int subtrahend, RecompiledLocation destination)
    {
        var extend = (Status & ExtendFlag) >> 4;
        var binary = original - subtrahend - extend;
        var result = binary;
        if ((original & 15) < (subtrahend & 15) + extend)
        {
            result -= 6;
        }

        var borrow = result < 0;
        if (binary < 0)
        {
            result -= 0x60;
        }

        WriteDecimal(destination, result, borrow, (binary & ~result & 0x80) != 0);
    }

    private void WriteDecimal(RecompiledLocation destination, int result, bool carry, bool overflow)
    {
        var value = (byte)result;
        SetFlag(ExtendFlag | CarryFlag, carry);
        SetFlag(OverflowFlag, overflow);
        SetFlag(NegativeFlag, (value & 0x80) != 0);
        SetFlag(ZeroFlag, value == 0 && (Status & ZeroFlag) != 0);
        Write(destination, RecompiledSize.Byte, value);
    }

    private void LogicFlags(uint value, RecompiledSize size)
    {
        Status &= 0xFFF0;
        value &= Mask(size);
        if (value == 0)
        {
            Status |= ZeroFlag;
        }

        if ((value & Sign(size)) != 0)
        {
            Status |= NegativeFlag;
        }
    }

    private void SetFlag(ushort flag, bool value)
    {
        Status = (ushort)(Status & ~flag);
        if (value)
        {
            Status |= flag;
        }
    }

    private uint Mask(RecompiledSize size)
    {
        return size switch
        {
            RecompiledSize.Byte => 0xFF,
            RecompiledSize.Word => 0xFFFF,
            _ => 0xFFFFFFFF,
        };
    }

    private uint Sign(RecompiledSize size)
    {
        return size switch
        {
            RecompiledSize.Byte => 0x80,
            RecompiledSize.Word => 0x8000,
            _ => 0x80000000,
        };
    }
}
