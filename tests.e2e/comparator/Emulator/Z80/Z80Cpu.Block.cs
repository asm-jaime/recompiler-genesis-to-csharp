namespace GenesisRecompiler.Comparator.Emulator.Z80;

public sealed partial class Z80Cpu
{
    private void ExecuteBlock(int opcode)
    {
        var direction = 1;

        if ((opcode & 8) != 0)
        {
            direction = -1;
        }

        var repeat = (opcode & 0x10) != 0;
        var operation = opcode & 3;
        var operand = (byte)0;
        var continueRepeating = false;
        flagsModified = true;
        cycles += 8;

        switch (operation)
        {
            case 0:
                operand = bus.ReadMemory(State.RegisterHl);
                bus.WriteMemory(State.RegisterDe, operand);
                State.RegisterHl = (ushort)(State.RegisterHl + direction);
                State.RegisterDe = (ushort)(State.RegisterDe + direction);
                State.RegisterBc--;
                var sum = (byte)(State.Accumulator + operand);
                State.Flags = (byte)((State.Flags & (Sign | Zero | Carry)) |
                    (sum & Flag3) | ((sum & 2) << 4));

                if (State.RegisterBc != 0)
                {
                    State.Flags |= ParityOverflow;
                    continueRepeating = true;
                }

                break;
            case 1:
                operand = bus.ReadMemory(State.RegisterHl);
                State.RegisterHl = (ushort)(State.RegisterHl + direction);
                State.RegisterBc--;
                State.Memptr = (ushort)(State.Memptr + direction);
                var difference = (byte)(State.Accumulator - operand);
                var halfCarry = (State.Accumulator ^ operand ^ difference) & HalfCarry;
                var adjusted = (byte)(difference - (halfCarry >> 4));
                var compareFlags = (State.Flags & Carry) | Subtract | halfCarry |
                    (difference & Sign) | (adjusted & Flag3) | ((adjusted & 2) << 4);

                if (difference == 0)
                {
                    compareFlags |= Zero;
                }

                if (State.RegisterBc != 0)
                {
                    compareFlags |= ParityOverflow;
                    continueRepeating = difference != 0;
                }

                State.Flags = (byte)compareFlags;
                break;
            case 2:
                operand = bus.ReadPort(State.RegisterBc);
                bus.WriteMemory(State.RegisterHl, operand);
                State.Memptr = (ushort)(State.RegisterBc + direction);
                State.RegisterHl = (ushort)(State.RegisterHl + direction);
                State.RegisterB--;
                SetBlockIoFlags(operand, operand + (byte)(State.RegisterC + direction));
                continueRepeating = State.RegisterB != 0;
                break;
            case 3:
                operand = bus.ReadMemory(State.RegisterHl);
                State.RegisterB--;
                bus.WritePort(State.RegisterBc, operand);
                State.RegisterHl = (ushort)(State.RegisterHl + direction);
                State.Memptr = (ushort)(State.RegisterBc + direction);
                SetBlockIoFlags(operand, operand + State.RegisterL);
                continueRepeating = State.RegisterB != 0;
                break;
        }

        if (repeat && continueRepeating)
        {
            State.ProgramCounter -= 2;
            State.Memptr = (ushort)(State.ProgramCounter + 1);
            State.Flags = (byte)((State.Flags & ~(Flag3 | Flag5)) |
                ((State.ProgramCounter >> 8) & (Flag3 | Flag5)));
            cycles += 5;

            if (operation >= 2)
            {
                AdjustRepeatingIoFlags(operand);
            }
        }
    }

    private void SetBlockIoFlags(byte operand, int sum)
    {
        var flags = logicalFlags[State.RegisterB] & ~ParityOverflow;
        flags |= (operand >> 6) & Subtract;

        if (sum > 255)
        {
            flags |= HalfCarry | Carry;
        }

        if (HasEvenParity((sum & 7) ^ State.RegisterB))
        {
            flags |= ParityOverflow;
        }

        State.Flags = (byte)flags;
    }

    private void AdjustRepeatingIoFlags(byte operand)
    {
        var parityOperand = State.RegisterB & 7;

        if ((State.Flags & Carry) != 0)
        {
            State.Flags &= unchecked((byte)~HalfCarry);

            if ((operand & 0x80) != 0)
            {
                parityOperand = (State.RegisterB - 1) & 7;

                if ((State.RegisterB & 0x0f) == 0)
                {
                    State.Flags |= HalfCarry;
                }
            }
            else
            {
                parityOperand = (State.RegisterB + 1) & 7;

                if ((State.RegisterB & 0x0f) == 0x0f)
                {
                    State.Flags |= HalfCarry;
                }
            }
        }

        if (HasEvenParity(parityOperand) is false)
        {
            State.Flags ^= ParityOverflow;
        }
    }
}
