namespace GenesisRecompiler.Reference;

public sealed partial class M68000Processor
{
    private void Arithmetic()
    {
        Begin();
        var group = decoded.Group;
        var mode = decoded.SourceMode;
        var register = decoded.SourceRegister;
        var targetRegister = decoded.TargetRegister;
        var operation = decoded.Operation;
        var operandSize = OperandSize();
        var effective = Resolve(mode, register, operandSize);
        var effectiveValue = ReadOperand(effective, operandSize);
        var dataValue = data[targetRegister] & Mask(operandSize);
        var toMemory = operation >= 4;
        var sourceValue = effectiveValue;
        var destinationValue = dataValue;
        if (toMemory)
        {
            sourceValue = dataValue;
            destinationValue = effectiveValue;
        }
        uint result;
        if (group is 9 or 13 || (group == 11 && toMemory is false))
        {
            result = Calculate(sourceValue, destinationValue, operandSize, group != 13, compare: group == 11);
        }
        else
        {
            result = group switch
            {
                8 => sourceValue | destinationValue,
                12 => sourceValue & destinationValue,
                _ => sourceValue ^ destinationValue
            };
            LogicFlags(result, operandSize);
        }
        if (group == 11 && toMemory is false)
        {
            if (operandSize == 4)
            {
                cycles += 2;
            }
            return;
        }
        if (toMemory)
        {
            WriteOperand(effective, operandSize, result, true);
            if (mode == 0 && operandSize == 4)
            {
                cycles += 4;
            }
        }
        else
        {
            SetData(targetRegister, operandSize, result);
            if (operandSize == 4)
            {
                cycles += 2;
                if (mode is 0 or 1 || (mode == 7 && register == 4))
                {
                    cycles += 2;
                }
            }
        }
    }

    private void ComparePostincrement()
    {
        var register = decoded.SourceRegister;
        var targetRegister = decoded.TargetRegister;
        Begin();
        var size = OperandSize();
        var source = ReadComparePostincrement(register, size, true);
        var destination = ReadComparePostincrement(targetRegister, size, false);
        Calculate(source, destination, size, true, compare: true);
    }

    private void Exchange()
    {
        var register = decoded.SourceRegister;
        var targetRegister = decoded.TargetRegister;
        Begin();
        var exchange = (opcode >> 3) & 31;
        if (exchange == 8)
        {
            (data[register], data[targetRegister]) = (data[targetRegister], data[register]);
        }
        else if (exchange == 9)
        {
            var original = GetAddress(register);
            SetAddress(register, GetAddress(targetRegister));
            SetAddress(targetRegister, original);
        }
        else
        {
            var original = data[targetRegister];
            data[targetRegister] = GetAddress(register);
            SetAddress(register, original);
        }
        cycles += 2;
    }

    private void AddressArithmetic()
    {
        Begin();
        var group = decoded.Group;
        var mode = decoded.SourceMode;
        var register = decoded.SourceRegister;
        var targetRegister = decoded.TargetRegister;
        var operation = decoded.Operation;
        var size = 2;
        if (operation == 7)
        {
            size = 4;
        }
        var operand = Resolve(mode, register, size);
        var value = ReadOperand(operand, size);
        if (size == 2)
        {
            value = SignedWord(value);
        }
        var original = GetAddress(targetRegister);
        if (group == 11)
        {
            Calculate(value, original, 4, true, compare: true);
            cycles += 2;
        }
        else
        {
            if (group == 9)
            {
                SetAddress(targetRegister, original - value);
            }
            else
            {
                SetAddress(targetRegister, original + value);
            }
            cycles += 4;
            if (size == 4 && mode >= 2 && (mode != 7 || register != 4))
            {
                cycles -= 2;
            }
        }
    }

    private void MultiplyDivide()
    {
        Begin();
        var group = decoded.Group;
        var mode = decoded.SourceMode;
        var register = decoded.SourceRegister;
        var targetRegister = decoded.TargetRegister;
        var operation = decoded.Operation;
        var source = ReadOperand(Resolve(mode, register, 2), 2);
        if (group == 12)
        {
            Multiply(source, targetRegister, operation == 7);
        }
        else
        {
            Divide(source, targetRegister, operation == 7);
        }
    }

    private uint ReadComparePostincrement(int register, int size, bool source)
    {
        var location = GetAddress(register);
        faultReturnAddress = instructionAddress + 4;
        if (size == 1)
        {
            return ReadOperand(Resolve(3, register, 1), 1);
        }
        if (source)
        {
            IncrementAddress(register, 2);
        }
        var upper = ReadWord(location);
        if (size == 2)
        {
            if (source is false)
            {
                IncrementAddress(register, 2);
            }
            return upper;
        }
        var value = ((uint)upper << 16) | ReadWord(location + 2);
        if (source)
        {
            IncrementAddress(register, 2);
        }
        else
        {
            IncrementAddress(register, 4);
        }
        return value;
    }

    private void ExtendArithmetic()
    {
        Begin();
        var size = OperandSize();
        var sourceRegister = decoded.SourceRegister;
        var destinationRegister = decoded.TargetRegister;
        uint source;
        uint destination;
        Operand destinationOperand;
        if ((opcode & 8) != 0)
        {
            if (size == 4)
            {
                cycles += 2;
                faultReturnAddress = instructionAddress + 4;
                var sourceLocation = GetAddress(sourceRegister) - 4;
                var sourceLower = ReadWord(sourceLocation + 2);
                source = ((uint)ReadWord(sourceLocation) << 16) | sourceLower;
                SetAddress(sourceRegister, sourceLocation);
                destinationOperand = new(4, destinationRegister, GetAddress(destinationRegister) - 4, 0);
                var destinationLower = ReadWord(destinationOperand.Location + 2);
                destination = ((uint)ReadWord(destinationOperand.Location) << 16) | destinationLower;
                SetAddress(destinationRegister, destinationOperand.Location);
            }
            else
            {
                source = ReadOperand(Resolve(4, sourceRegister, size), size);
                destinationOperand = Resolve(4, destinationRegister, size);
                cycles -= 2;
                destination = ReadOperand(destinationOperand, size);
            }
        }
        else
        {
            source = data[sourceRegister];
            destinationOperand = Resolve(0, destinationRegister, size);
            destination = data[destinationRegister];
            if (size == 4)
            {
                cycles += 4;
            }
        }
        var result = Calculate(source, destination, size, (opcode & 0x4000) == 0, true);
        WriteOperand(destinationOperand, size, result, true);
    }

    private void DecimalArithmetic()
    {
        Begin();
        var sourceRegister = decoded.SourceRegister;
        var destinationRegister = decoded.TargetRegister;
        uint source;
        uint destination;
        Operand destinationOperand;
        if ((opcode & 8) != 0)
        {
            source = ReadOperand(Resolve(4, sourceRegister, 1), 1);
            destinationOperand = Resolve(4, destinationRegister, 1);
            destination = ReadOperand(destinationOperand, 1);
            cycles -= 2;
        }
        else
        {
            source = data[sourceRegister] & 255;
            destination = data[destinationRegister] & 255;
            destinationOperand = Resolve(0, destinationRegister, 1);
            cycles += 2;
        }
        var result = DecimalCalculate(source, destination, (opcode & 0x4000) == 0);
        WriteOperand(destinationOperand, 1, result, true);
    }

    private uint DecimalCalculate(uint source, uint destination, bool subtract)
    {
        var extend = (status >> 4) & 1;
        var oldZero = status & 4;
        int binary;
        int corrected;
        bool carry;
        bool overflow;
        if (subtract)
        {
            binary = (int)destination - (int)source - extend;
            corrected = binary;
            if ((destination & 15) < (source & 15) + extend)
            {
                corrected -= 6;
            }
            carry = corrected < 0;
            if (binary < 0)
            {
                corrected -= 0x60;
            }
            overflow = (binary & ~corrected & 0x80) != 0;
        }
        else
        {
            binary = (int)destination + (int)source + extend;
            corrected = binary;
            if ((destination & 15) + (source & 15) + extend > 9)
            {
                corrected += 6;
            }
            carry = corrected >= 0xA0;
            if (carry)
            {
                corrected += 0x60;
            }
            overflow = (~binary & corrected & 0x80) != 0;
        }
        LogicFlags((uint)corrected, 1);
        if (oldZero == 0)
        {
            status &= 0xFFFB;
        }
        status &= 0xFFEF;
        if (carry)
        {
            status |= 17;
        }
        if (overflow)
        {
            status |= 2;
        }
        return (uint)corrected & 255;
    }

    private void Multiply(uint source, int register, bool signed)
    {
        uint result;
        uint countValue;
        if (signed)
        {
            result = unchecked((uint)((short)source * (short)data[register]));
            countValue = ((source << 1) ^ source) & 0xFFFF;
        }
        else
        {
            result = source * (ushort)data[register];
            countValue = source;
        }
        cycles += 34 + 2 * System.Numerics.BitOperations.PopCount(countValue);
        data[register] = result;
        LogicFlags(result, 4);
    }

    private void Divide(uint source, int register, bool signed)
    {
        var dividend = data[register];
        if (source == 0)
        {
            Exception(5, programCounter - 4);
            return;
        }
        status &= 0xFFF0;
        if (signed)
        {
            var divisor = (short)source;
            var signedDividend = (int)dividend;
            var quotient = (long)signedDividend / divisor;
            var remainder = (long)signedDividend % divisor;
            cycles += SignedDivisionCycles(signedDividend, divisor);
            if (quotient is < short.MinValue or > short.MaxValue)
            {
                status |= 10;
            }
            else
            {
                data[register] = ((uint)(ushort)remainder << 16) | (ushort)quotient;
                LogicFlags((uint)quotient, 2);
            }
        }
        else
        {
            cycles += UnsignedDivisionCycles(dividend, source);
            var quotient = dividend / source;
            if (quotient > 0xFFFF)
            {
                status |= 10;
            }
            else
            {
                data[register] = ((dividend % source) << 16) | quotient;
                LogicFlags(quotient, 2);
            }
        }
    }

    private int UnsignedDivisionCycles(uint dividend, uint divisor)
    {
        if ((dividend >> 16) >= divisor)
        {
            return 6;
        }
        var microcycles = 38;
        var shiftedDivisor = divisor << 16;
        for (var index = 0; index < 15; index++)
        {
            var previous = dividend;
            dividend <<= 1;
            if ((previous & 0x80000000) != 0)
            {
                dividend -= shiftedDivisor;
            }
            else
            {
                microcycles += 2;
                if (dividend >= shiftedDivisor)
                {
                    dividend -= shiftedDivisor;
                    microcycles--;
                }
            }
        }
        return microcycles * 2 - 4;
    }

    private int SignedDivisionCycles(int dividend, short divisor)
    {
        var microcycles = 4;
        if (dividend < 0)
        {
            microcycles++;
        }
        var absoluteDividend = (ulong)Math.Abs((long)dividend);
        var absoluteDivisor = (uint)Math.Abs((int)divisor);
        if ((absoluteDividend >> 16) >= absoluteDivisor)
        {
            return (microcycles + 2) * 2;
        }
        var quotient = (uint)(absoluteDividend / absoluteDivisor);
        microcycles += 55;
        if (divisor >= 0)
        {
            if (dividend >= 0)
            {
                microcycles--;
            }
            else
            {
                microcycles++;
            }
        }
        for (var index = 0; index < 15; index++)
        {
            if ((quotient & 0x8000) == 0)
            {
                microcycles++;
            }
            quotient <<= 1;
        }
        return microcycles * 2;
    }

    private void Shift()
    {
        Begin();
        var memory = (opcode & 0xC0) == 0xC0;
        var size = 2;
        var operation = (opcode >> 9) & 3;
        var count = 1;
        var mode = decoded.SourceMode;
        if (memory is false)
        {
            size = OperandSize();
            operation = (opcode >> 3) & 3;
            mode = 0;
            count = decoded.TargetRegister;
            if ((opcode & 0x20) != 0)
            {
                count = (int)(data[count] & 63);
            }
            else if (count == 0)
            {
                count = 8;
            }
            cycles += 2 + count * 2;
            if (size == 4)
            {
                cycles += 2;
            }
        }
        var operand = Resolve(mode, decoded.SourceRegister, size);
        var value = ReadOperand(operand, size);
        var left = (opcode & 0x100) != 0;
        var sign = Sign(size);
        var mask = Mask(size);
        var extend = (status & 16) != 0;
        var carry = false;
        var overflow = false;
        if (operation == 2)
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
                if ((operation == 2 && extend) || (operation == 3 && carry))
                {
                    value |= 1;
                }
            }
            else
            {
                carry = (value & 1) != 0;
                value >>= 1;
                if ((operation == 0 && (previous & sign) != 0) || (operation == 2 && extend) || (operation == 3 && carry))
                {
                    value |= sign;
                }
            }
            if (operation == 0 && ((previous ^ value) & sign) != 0)
            {
                overflow = true;
            }
            if (operation != 3)
            {
                extend = carry;
            }
        }
        LogicFlags(value, size);
        if (operation != 3 && count != 0)
        {
            status &= 0xFFEF;
            if (extend)
            {
                status |= 16;
            }
        }
        if (carry)
        {
            status |= 1;
        }
        if (operation == 0 && left && overflow)
        {
            status |= 2;
        }
        WriteOperand(operand, size, value, true);
    }
}
