namespace GenesisRecompiler.Comparator.Emulator.Z80;

public sealed partial class Z80Cpu
{
    private void Arithmetic(int operation, byte operand)
    {
        flagsModified = true;

        if (operation is 4 or 5 or 6)
        {
            State.Accumulator = operation switch
            {
                4 => (byte)(State.Accumulator & operand),
                5 => (byte)(State.Accumulator ^ operand),
                _ => (byte)(State.Accumulator | operand)
            };
            State.Flags = logicalFlags[State.Accumulator];

            if (operation == 4)
            {
                State.Flags |= HalfCarry;
            }

            return;
        }

        var accumulator = State.Accumulator;
        var carryIn = 0;

        if (operation is 1 or 3)
        {
            carryIn = State.Flags & Carry;
        }

        var result = accumulator + operand + carryIn;
        var overflow = (~(accumulator ^ operand) & (accumulator ^ result) & 0x80) >> 5;
        var subtractFlag = 0;

        if (operation is 2 or 3 or 7)
        {
            result = accumulator - operand - carryIn;
            overflow = ((accumulator ^ operand) & (accumulator ^ result) & 0x80) >> 5;
            subtractFlag = Subtract;
        }

        var resultByte = (byte)result;
        var flags = (resultByte & (Sign | Flag3 | Flag5)) | overflow | subtractFlag;
        flags |= (accumulator ^ operand ^ result) & HalfCarry;
        flags |= (result >> 8) & Carry;

        if (resultByte == 0)
        {
            flags |= Zero;
        }

        if (operation == 7)
        {
            flags = (flags & ~(Flag3 | Flag5)) | (operand & (Flag3 | Flag5));
        }
        else
        {
            State.Accumulator = resultByte;
        }

        State.Flags = (byte)flags;
    }

    private byte IncrementByte(byte operand, bool decrement)
    {
        flagsModified = true;
        var result = (byte)(operand + 1);
        var overflowOperand = 0x7f;
        var subtractFlag = 0;

        if (decrement)
        {
            result = (byte)(operand - 1);
            overflowOperand = 0x80;
            subtractFlag = Subtract;
        }

        var flags = (State.Flags & Carry) | (result & (Sign | Flag3 | Flag5)) | subtractFlag;
        flags |= (result ^ operand) & HalfCarry;

        if (result == 0)
        {
            flags |= Zero;
        }

        if (operand == overflowOperand)
        {
            flags |= ParityOverflow;
        }

        State.Flags = (byte)flags;
        return result;
    }

    private void AddPair(ushort operand)
    {
        flagsModified = true;
        var initial = IndexPair;
        var result = initial + operand;
        State.Memptr = (ushort)(initial + 1);
        IndexPair = (ushort)result;
        State.Flags = (byte)((State.Flags & (Sign | Zero | ParityOverflow)) |
            ((result >> 8) & (Flag3 | Flag5)) |
            (((initial ^ operand ^ result) >> 8) & HalfCarry) |
            ((result >> 16) & Carry));
    }

    private void ArithmeticPair(ushort operand, bool subtract)
    {
        flagsModified = true;
        var initial = State.RegisterHl;
        var carryIn = State.Flags & Carry;
        var result = initial + operand + carryIn;
        var overflow = (~(initial ^ operand) & (initial ^ result) & 0x8000) >> 13;
        var subtractFlag = 0;

        if (subtract)
        {
            result = initial - operand - carryIn;
            overflow = ((initial ^ operand) & (initial ^ result) & 0x8000) >> 13;
            subtractFlag = Subtract;
        }

        State.Memptr = (ushort)(initial + 1);
        State.RegisterHl = (ushort)result;
        var flags = ((result >> 8) & (Sign | Flag3 | Flag5)) | overflow | subtractFlag;
        flags |= ((initial ^ operand ^ result) >> 8) & HalfCarry;
        flags |= (result >> 16) & Carry;

        if (State.RegisterHl == 0)
        {
            flags |= Zero;
        }

        State.Flags = (byte)flags;
    }

    private void ExecuteAccumulator(int operation)
    {
        flagsModified = true;

        if (operation <= 3)
        {
            var savedFlags = State.Flags;
            State.Accumulator = Rotate(operation, State.Accumulator);
            State.Flags = (byte)((savedFlags & (Sign | Zero | ParityOverflow)) |
                (State.Accumulator & (Flag3 | Flag5)) | (State.Flags & Carry));
            return;
        }

        switch (operation)
        {
            case 4:
                DecimalAdjust();
                break;
            case 5:
                State.Accumulator = (byte)~State.Accumulator;
                State.Flags = (byte)((State.Flags & (Sign | Zero | ParityOverflow | Carry)) |
                    HalfCarry | Subtract | (State.Accumulator & (Flag3 | Flag5)));
                break;
            case 6:
            case 7:
                var undocumented = State.Accumulator & (Flag3 | Flag5);

                if (previousFlagLatch == 0)
                {
                    undocumented |= State.Flags & (Flag3 | Flag5);
                }

                var carryFlags = Carry;

                if (operation == 7)
                {
                    carryFlags = (State.Flags & Carry) << 4;
                    carryFlags |= (State.Flags ^ Carry) & Carry;
                }

                State.Flags = (byte)((State.Flags & (Sign | Zero | ParityOverflow)) | undocumented | carryFlags);
                break;
        }
    }

    private void DecimalAdjust()
    {
        var initial = State.Accumulator;
        var correction = 0;
        var carryFlag = State.Flags & Carry;

        if ((State.Flags & HalfCarry) != 0 || (initial & 0x0f) > 9)
        {
            correction |= 0x06;
        }

        if (carryFlag != 0 || initial > 0x99)
        {
            correction |= 0x60;
            carryFlag = Carry;
        }

        if ((State.Flags & Subtract) != 0)
        {
            State.Accumulator = (byte)(initial - correction);
        }
        else
        {
            State.Accumulator = (byte)(initial + correction);
        }

        State.Flags = (byte)(logicalFlags[State.Accumulator] | carryFlag |
            (State.Flags & Subtract) | ((initial ^ State.Accumulator) & HalfCarry));
    }

    private byte Rotate(int operation, byte operand)
    {
        var carryIn = State.Flags & Carry;
        var carryOut = operand >> 7;
        var result = 0;

        switch (operation)
        {
            case 0: result = (operand << 1) | carryOut; break;
            case 1:
                carryOut = operand & 1;
                result = (operand >> 1) | (carryOut << 7);
                break;
            case 2: result = (operand << 1) | carryIn; break;
            case 3:
                carryOut = operand & 1;
                result = (operand >> 1) | (carryIn << 7);
                break;
            case 4: result = operand << 1; break;
            case 5:
                carryOut = operand & 1;
                result = (operand >> 1) | (operand & 0x80);
                break;
            case 6: result = (operand << 1) | 1; break;
            case 7:
                carryOut = operand & 1;
                result = operand >> 1;
                break;
        }

        var resultByte = (byte)result;
        State.Flags = (byte)(logicalFlags[resultByte] | carryOut);
        flagsModified = true;
        return resultByte;
    }
}
