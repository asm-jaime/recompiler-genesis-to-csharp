namespace GenesisRecompiler.Reference;

public sealed partial class M68000Processor
{
    private readonly record struct Operand(int Mode, int Register, uint Location, uint Immediate);

    private Operand Resolve(int mode, int register, int size)
    {
        uint location = 0;
        uint immediate = 0;
        programSpaceOperand = mode == 7 && register is 2 or 3;
        faultReturnAddress = instructionAddress + 2;
        if ((decoded.Group) == 0)
        {
            faultReturnAddress += (uint)OperandSize();
        }
        if (mode == 4 && size != 4)
        {
            faultReturnAddress += 2;
        }
        if (mode == 7 && register is 0 or 1)
        {
            faultReturnAddress = programCounter - 2;
            if (register == 1)
            {
                faultReturnAddress += 2;
            }
        }
        switch (mode)
        {
            case 2:
            case 3:
                location = GetAddress(register);
                break;
            case 4:
                var decrement = size;
                if (size == 1 && register == 7)
                {
                    decrement = 2;
                }
                location = GetAddress(register) - (uint)decrement;
                SetAddress(register, location);
                cycles += 2;
                break;
            case 5:
                location = GetAddress(register) + SignedWord(NextWord());
                break;
            case 6:
                location = Indexed(GetAddress(register));
                break;
            case 7:
                switch (register)
                {
                    case 0:
                        location = SignedWord(NextWord());
                        break;
                    case 1:
                        location = NextLong();
                        break;
                    case 2:
                        location = programCounter - 4;
                        location += SignedWord(NextWord());
                        break;
                    case 3:
                        location = Indexed(programCounter - 4);
                        break;
                    case 4:
                        if (size == 4)
                        {
                            immediate = NextLong();
                        }
                        else
                        {
                            immediate = NextWord() & Mask(size);
                        }
                        break;
                    default:
                        throw new InvalidOperationException($"Invalid effective address {opcode:X4}");
                }
                break;
        }
        return new(mode, register, location, immediate);
    }

    private uint Indexed(uint basis)
    {
        var extension = NextWord();
        var register = (extension >> 12) & 7;
        var index = data[register];
        if ((extension & 0x8000) != 0)
        {
            index = GetAddress(register);
        }
        if ((extension & 0x800) == 0)
        {
            index = SignedWord(index);
        }
        cycles += 2;
        return unchecked(basis + index + (uint)(sbyte)extension);
    }

    private uint ReadOperand(Operand operand, int size)
    {
        if (operand.Mode == 3 && size != 4)
        {
            IncrementAddress(operand.Register, size);
        }
        var value = operand.Mode switch
        {
            0 => data[operand.Register] & Mask(size),
            1 => GetAddress(operand.Register) & Mask(size),
            7 when operand.Register == 4 => operand.Immediate,
            _ => Read(operand.Location, size)
        };
        if (operand.Mode == 3 && size == 4)
        {
            IncrementAddress(operand.Register, size);
        }
        return value;
    }

    private void IncrementAddress(int register, int size)
    {
        if (size == 1 && register == 7)
        {
            size = 2;
        }
        SetAddress(register, GetAddress(register) + (uint)size);
    }

    private void WriteOperand(Operand operand, int size, uint value, bool readBefore = false)
    {
        if (operand.Mode == 0)
        {
            SetData(operand.Register, size, value);
            return;
        }
        if (operand.Mode == 1)
        {
            if (size == 2)
            {
                value = SignedWord(value);
            }
            SetAddress(operand.Register, value);
            return;
        }
        Write(operand.Location, size, value);
        if (operand.Mode == 3 && readBefore is false)
        {
            IncrementAddress(operand.Register, size);
        }
    }

    private void MoveQuick()
    {
        Begin();
        var register = decoded.TargetRegister;
        data[register] = unchecked((uint)(sbyte)opcode);
        LogicFlags(data[register], 4);
    }

    private void MoveData()
    {
        Begin();
        var size = decoded.Size;
        var source = Resolve(decoded.SourceMode, decoded.SourceRegister, size);
        var value = ReadOperand(source, size);
        LogicFlags(value, size);
        SetData(decoded.TargetRegister, size, value);
    }

    private void MoveAddress()
    {
        Begin();
        var size = decoded.Size;
        var source = Resolve(decoded.SourceMode, decoded.SourceRegister, size);
        var value = ReadOperand(source, size);
        if (size == 2)
        {
            value = SignedWord(value);
        }
        SetAddress(decoded.TargetRegister, value);
    }

    private void Move()
    {
        Begin();
        var size = decoded.Size;
        var savedStatus = status;
        var source = Resolve(decoded.SourceMode, decoded.SourceRegister, size);
        var value = ReadOperand(source, size);
        var destinationReturnAddress = programCounter - 2;
        var destination = Resolve(decoded.DestinationMode, decoded.TargetRegister, size);
        faultReturnAddress = destinationReturnAddress;
        if (destination.Mode == 7 && destination.Register == 1 && source.Mode <= 1)
        {
            faultReturnAddress += 2;
        }
        if (destination.Mode == 4 && size == 2)
        {
            faultOpcode = Prefetch[0];
        }
        if (destination.Mode == 4)
        {
            cycles -= 2;
        }
        if (destination.Mode != 1)
        {
            LogicFlags(value, size);
        }
        if (destination.Mode >= 2 && size == 4 && (destination.Location & 1) != 0)
        {
            if (destination.Mode is 5 or 6 && (source.Mode is 0 or 1 || (source.Mode == 7 && source.Register == 4)))
            {
                status |= (ushort)(savedStatus & 3);
            }
            if (destination.Mode is 2 or 3 || (destination.Mode == 7 && destination.Register == 1 && source.Mode >= 2))
            {
                if (source.Mode is 0 or 1 || (source.Mode == 7 && source.Register == 4))
                {
                    status = savedStatus;
                }
                else
                {
                    LogicFlags(value, 2);
                }
            }
        }
        if (destination.Mode == 4 && size != 1 && (destination.Location & 1) != 0)
        {
            cycles += 4;
        }
        if (destination.Mode == 7 && destination.Register == 1 && source.Mode >= 2 && size != 1 && (destination.Location & 1) != 0)
        {
            cycles -= 4;
        }
        if (destination.Mode == 4 && size == 4 && (destination.Location & 1) != 0)
        {
            SetAddress(destination.Register, GetAddress(destination.Register) + 4);
            Fault(destination.Location + 2, true, false);
        }
        WriteOperand(destination, size, value);
    }

    private void Immediate()
    {
        Begin();
        var size = OperandSize();
        uint source;
        if (size == 4)
        {
            source = NextLong();
        }
        else
        {
            source = NextWord() & Mask(size);
        }
        var operand = Resolve(decoded.SourceMode, decoded.SourceRegister, size);
        var destination = ReadOperand(operand, size);
        var operation = decoded.Condition;
        var result = operation switch
        {
            0 => source | destination,
            2 => source & destination,
            4 => Calculate(source, destination, size, true),
            6 => Calculate(source, destination, size, false),
            10 => source ^ destination,
            12 => Calculate(source, destination, size, true, compare: true),
            _ => throw new InvalidOperationException($"Immediate {opcode:X4}")
        };
        if (operation is 0 or 2 or 10)
        {
            LogicFlags(result, size);
        }
        if (operation != 12)
        {
            WriteOperand(operand, size, result, true);
        }
        if (operand.Mode == 0 && size == 4)
        {
            cycles += 4;
            if (operation == 12)
            {
                cycles -= 2;
            }
        }
    }

    private void ImmediateStatus()
    {
        var wholeStatus = (opcode & 0x40) != 0;
        if (wholeStatus && Privileged() is false)
        {
            return;
        }
        Begin();
        var immediate = NextWord();
        if (wholeStatus is false)
        {
            immediate &= 0xFF;
        }
        status = (decoded.Condition) switch
        {
            0 => (ushort)(status | immediate),
            2 when wholeStatus => (ushort)(status & immediate),
            2 => (ushort)(status & (immediate | 0xFF00)),
            10 => (ushort)(status ^ immediate),
            _ => status
        };
        status &= 0xA71F;
        cycles += 12;
    }

    private void Bit()
    {
        Begin();
        uint bitNumber;
        if ((opcode & 0x100) == 0)
        {
            bitNumber = NextWord();
        }
        else
        {
            bitNumber = data[decoded.TargetRegister];
        }
        var mode = decoded.SourceMode;
        var size = 1;
        if (mode == 0)
        {
            size = 4;
        }
        var operand = Resolve(mode, decoded.SourceRegister, size);
        var value = ReadOperand(operand, size);
        bitNumber &= (uint)(size * 8 - 1);
        var bitMask = 1u << (int)bitNumber;
        status &= 0xFFFB;
        if ((value & bitMask) == 0)
        {
            status |= 4;
        }
        var operation = (opcode >> 6) & 3;
        var result = operation switch { 1 => value ^ bitMask, 2 => value & ~bitMask, 3 => value | bitMask, _ => value };
        if (operation != 0)
        {
            WriteOperand(operand, size, result, true);
        }
        if (mode == 7 && (decoded.SourceRegister) == 4)
        {
            cycles += 2;
        }
        if (mode == 0)
        {
            cycles += 2;
            if (operation != 0 && bitNumber >= 16)
            {
                cycles += 2;
            }
            if (operation == 2)
            {
                cycles += 2;
            }
        }
    }

    private void MovePeripheral()
    {
        Begin();
        var register = decoded.TargetRegister;
        var location = GetAddress(decoded.SourceRegister) + SignedWord(NextWord());
        var size = 2;
        if ((opcode & 0x40) != 0)
        {
            size = 4;
        }
        uint value = 0;
        for (var index = 0; index < size; index++)
        {
            if ((opcode & 0x80) != 0)
            {
                Write(location + (uint)index * 2, 1, data[register] >> ((size - index - 1) * 8));
            }
            else
            {
                value = (value << 8) | Read(location + (uint)index * 2, 1);
            }
        }
        if ((opcode & 0x80) == 0)
        {
            SetData(register, size, value);
        }
    }

    private void Quick()
    {
        var condition = decoded.Condition;
        var mode = decoded.SourceMode;
        var register = decoded.SourceRegister;
        if ((opcode & 0xC0) == 0xC0)
        {
            if (mode == 1)
            {
                DecrementBranch(condition, register);
                return;
            }
            Begin();
            var operand = Resolve(mode, register, 1);
            ReadOperand(operand, 1);
            uint value = 0;
            if (Condition(condition))
            {
                value = 255;
                if (mode == 0)
                {
                    cycles += 2;
                }
            }
            WriteOperand(operand, 1, value, true);
            return;
        }
        Begin();
        var size = OperandSize();
        uint source = (uint)(decoded.TargetRegister);
        if (source == 0)
        {
            source = 8;
        }
        var destination = Resolve(mode, register, size);
        if (mode == 1)
        {
            var value = GetAddress(register);
            if ((opcode & 0x100) != 0)
            {
                value -= source;
            }
            else
            {
                value += source;
            }
            SetAddress(register, value);
            cycles += 4;
            return;
        }
        var result = Calculate(source, ReadOperand(destination, size), size, (opcode & 0x100) != 0);
        WriteOperand(destination, size, result, true);
        if (mode == 0 && size == 4)
        {
            cycles += 4;
        }
    }

    private void Branch()
    {
        var condition = decoded.Condition;
        var displacement = (int)(sbyte)opcode;
        var target = instructionAddress + 2;
        if ((opcode & 255) == 0)
        {
            displacement = (short)Prefetch[1];
        }
        if (condition == 1)
        {
            var returnAddress = instructionAddress + 2;
            if ((opcode & 255) == 0)
            {
                returnAddress += 2;
            }
            cycles += 2;
            PushLong(returnAddress);
            faultReturnAddress = unchecked(target + (uint)displacement);
            Refill(faultReturnAddress);
            return;
        }
        if (Condition(condition))
        {
            cycles += 2;
            Refill(unchecked(target + (uint)displacement));
        }
        else
        {
            Begin();
            cycles += 4;
            if ((opcode & 255) == 0)
            {
                NextWord();
            }
        }
    }

    private void DecrementBranch(int condition, int register)
    {
        var displacement = (short)Prefetch[1];
        if (Condition(condition))
        {
            Begin();
            NextWord();
            cycles += 4;
            return;
        }
        var counter = (ushort)(data[register] - 1);
        if (counter == 0xFFFF)
        {
            SetData(register, 2, counter);
            Begin();
            NextWord();
            cycles += 6;
            return;
        }
        cycles += 2;
        faultReturnAddress = instructionAddress + 4;
        Refill(unchecked(instructionAddress + 2 + (uint)displacement));
        SetData(register, 2, counter);
    }
}
