namespace GenesisRecompiler.Reference;

public sealed partial class M68000Processor
{
    private void Miscellaneous()
    {
        Begin();
        var sizeValue = OperandSize();
        var operation = decoded.Condition;
        if ((opcode & 0xFFC0) == 0x4800)
        {
            sizeValue = 1;
        }
        var destination = Resolve(decoded.SourceMode, decoded.SourceRegister, sizeValue);
        var original = ReadOperand(destination, sizeValue);
        uint result;
        if ((opcode & 0xFFC0) == 0x4800)
        {
            result = DecimalCalculate(original, 0, true);
            WriteOperand(destination, 1, result, true);
            if (destination.Mode == 0)
            {
                cycles += 2;
            }
            return;
        }
        result = operation switch
        {
            0 => Calculate(original, 0, sizeValue, true, true),
            2 => 0,
            4 => Calculate(original, 0, sizeValue, true),
            6 => ~original,
            10 => original,
            _ => throw new InvalidOperationException($"Miscellaneous {opcode:X4}")
        };
        if (operation is 2 or 6 or 10)
        {
            LogicFlags(result, sizeValue);
        }
        if (operation != 10)
        {
            WriteOperand(destination, sizeValue, result, true);
            if (destination.Mode == 0 && sizeValue == 4)
            {
                cycles += 2;
            }
        }
    }

    private void TestAndSet()
    {
        Begin();
        var destination = Resolve(decoded.SourceMode, decoded.SourceRegister, 1);
        if (destination.Mode == 0)
        {
            var original = data[destination.Register] & 0xFF;
            LogicFlags(original, 1);
            SetData(destination.Register, 1, original | 0x80);
            return;
        }
        if (destination.Mode == 3)
        {
            IncrementAddress(destination.Register, 1);
        }
        var location = destination.Location & 0xFFFFFF;
        cycles += 4;
        var value = bus.ReadByte(location, M68000AccessKind.ReadModifyWrite, Supervisor);
        LogicFlags(value, 1);
        cycles += 4;
        bus.WriteByte(location, (byte)(value | 0x80), M68000AccessKind.ReadModifyWrite, Supervisor);
        cycles += 2;
    }

    private void Trap()
    {
        Exception(32 + (opcode & 15), instructionAddress + 2);
    }

    private void MoveUserStack()
    {
        if (Privileged() is false)
        {
            return;
        }
        Begin();
        if ((opcode & 8) == 0)
        {
            userStack = GetAddress(decoded.SourceRegister);
        }
        else
        {
            SetAddress(decoded.SourceRegister, userStack);
        }
    }

    private void Link()
    {
        Begin();
        var displacement = SignedWord(NextWord());
        var register = decoded.SourceRegister;
        var value = GetAddress(register);
        PushLong(value);
        SetAddress(register, Stack);
        Stack += displacement;
    }

    private void Unlink()
    {
        Begin();
        var register = decoded.SourceRegister;
        var location = GetAddress(register);
        faultReturnAddress = instructionAddress + 4;
        var value = ReadLong(location);
        Stack = location + 4;
        SetAddress(register, value);
    }

    private void LoadEffectiveAddress()
    {
        Begin();
        var operand = Resolve(decoded.SourceMode, decoded.SourceRegister, 4);
        SetAddress(decoded.TargetRegister, operand.Location);
        if (operand.Mode == 6 || (operand.Mode == 7 && operand.Register == 3))
        {
            cycles += 2;
        }
    }

    private void Check()
    {
        Begin();
        var bound = (short)ReadOperand(Resolve(decoded.SourceMode, decoded.SourceRegister, 2), 2);
        var value = (short)data[decoded.TargetRegister];
        status &= 0xFFF0;
        cycles += 6;
        if (value < 0 || value > bound)
        {
            status &= 0xFFF7;
            if (value < 0)
            {
                status |= 8;
            }
            cycles -= 6;
            if (value < 0 && (short)(value - bound) <= 0)
            {
                cycles += 2;
            }
            Exception(6, programCounter - 4);
        }
    }

    private void Swap()
    {
        Begin();
        var register = decoded.SourceRegister;
        data[register] = (data[register] << 16) | (data[register] >> 16);
        LogicFlags(data[register], 4);
    }

    private void Extend()
    {
        Begin();
        var register = decoded.SourceRegister;
        var size = 2;
        var value = unchecked((uint)(sbyte)data[register]);
        if ((opcode & 0x40) != 0)
        {
            size = 4;
            value = SignedWord(data[register]);
        }
        SetData(register, size, value);
        LogicFlags(value, size);
    }

    private void PushEffectiveAddress()
    {
        Begin();
        var operand = Resolve(decoded.SourceMode, decoded.SourceRegister, 4);
        PushLong(operand.Location);
        if (operand.Mode == 6 || (operand.Mode == 7 && operand.Register == 3))
        {
            cycles += 2;
        }
    }

    private void SystemInstruction()
    {
        if (opcode is 0x4E70 or 0x4E72 or 0x4E73 && Privileged() is false)
        {
            return;
        }
        switch (opcode)
        {
            case 0x4E70:
                Begin();
                bus.ResetDevices();
                cycles += 128;
                break;
            case 0x4E71:
                Begin();
                break;
            case 0x4E72:
                status = (ushort)(Prefetch[1] & 0xA71F);
                stopped = true;
                cycles = 4;
                break;
            case 0x4E73:
                var restoredStatus = PopWord();
                var restoredAddress = PopLong();
                status = (ushort)(restoredStatus & 0xA71F);
                Refill(restoredAddress);
                break;
            case 0x4E75:
                Refill(PopLong());
                break;
            case 0x4E76:
                Begin();
                if ((status & 2) != 0)
                {
                    cycles -= 4;
                    Exception(7, instructionAddress + 2);
                }
                break;
            case 0x4E77:
                var restoredFlags = PopWord();
                status = (ushort)((status & 0xFF00) | (restoredFlags & 31));
                Refill(PopLong());
                break;
            default:
                Illegal();
                break;
        }
    }

    private void Jump()
    {
        var mode = decoded.SourceMode;
        var register = decoded.SourceRegister;
        uint target;
        if (mode == 2)
        {
            target = GetAddress(register);
        }
        else
        {
            Begin();
            target = Resolve(mode, register, 4).Location;
            cycles -= 8;
        }
        faultReturnAddress = instructionAddress + 2;
        if ((opcode & 0x40) == 0)
        {
            if ((target & 1) != 0)
            {
                faultReturnAddress = instructionAddress + 4;
                if (mode == 2)
                {
                    faultReturnAddress -= 2;
                }
                if (mode == 7 && register == 1)
                {
                    faultReturnAddress += 2;
                }
                cycles += mode switch
                {
                    6 => 4,
                    7 when register == 3 => 4,
                    5 => 2,
                    7 when register is 0 or 2 => 2,
                    _ => 0
                };
                Fault(target, false, true);
            }
            var returnAddress = programCounter - 2;
            if (mode != 2)
            {
                returnAddress -= 2;
            }
            PushLong(returnAddress);
        }
        if (mode is 5 || (mode == 7 && register is 0 or 2))
        {
            cycles += 2;
        }
        else if (mode == 6 || (mode == 7 && register == 3))
        {
            cycles += 4;
        }
        Refill(target);
    }

    private void MoveStatus()
    {
        var operation = opcode & 0xFFC0;
        if (operation == 0x46C0 && Privileged() is false)
        {
            return;
        }
        Begin();
        var operand = Resolve(decoded.SourceMode, decoded.SourceRegister, 2);
        if (operation == 0x40C0)
        {
            if (operand.Mode != 0)
            {
                ReadOperand(operand, 2);
            }
            else
            {
                cycles += 2;
            }
            WriteOperand(operand, 2, status, true);
            return;
        }
        var value = ReadOperand(operand, 2);
        if (operation == 0x46C0)
        {
            status = (ushort)(value & 0xA71F);
        }
        else
        {
            status = (ushort)(((uint)status & 0xFF00) | (value & 31));
        }
        cycles += 8;
    }

    private void MoveMultiple()
    {
        Begin();
        var mask = NextWord();
        var mode = decoded.SourceMode;
        var register = decoded.SourceRegister;
        var size = 2;
        if ((opcode & 0x40) != 0)
        {
            size = 4;
        }
        var location = GetAddress(register);
        if (mode != 4)
        {
            location = Resolve(mode, register, size).Location;
        }
        faultReturnAddress = programCounter - 2;
        var load = (opcode & 0x400) != 0;
        for (var index = 0; index < 16; index++)
        {
            if ((mask & (1 << index)) == 0)
            {
                continue;
            }
            var mapped = index;
            if (mode == 4)
            {
                mapped = 15 - index;
                location -= (uint)size;
            }
            if (load)
            {
                var value = Read(location, size);
                if (size == 2)
                {
                    value = SignedWord(value);
                }
                if (mapped < 8)
                {
                    data[mapped] = value;
                }
                else
                {
                    SetAddress(mapped - 8, value);
                }
            }
            else
            {
                uint value;
                if (mapped < 8)
                {
                    value = data[mapped];
                }
                else
                {
                    value = GetAddress(mapped - 8);
                }
                if (mode == 4 && size == 4)
                {
                    Write(location + 2, 2, value);
                    Write(location, 2, value >> 16);
                }
                else
                {
                    Write(location, size, value);
                }
            }
            if (mode != 4)
            {
                location += (uint)size;
            }
        }
        if (mode is 3 or 4)
        {
            SetAddress(register, location);
        }
        if (load)
        {
            ReadWord(location);
        }
    }
}
