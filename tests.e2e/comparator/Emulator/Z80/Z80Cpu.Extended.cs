namespace GenesisRecompiler.Comparator.Emulator.Z80;

public sealed partial class Z80Cpu
{
    private void ExecuteExtended(int opcode)
    {
        var destinationCode = (opcode >> 3) & 7;
        var pairCode = destinationCode >> 1;
        var alternateOperation = (destinationCode & 1) != 0;

        if ((opcode & 0xc0) == 0x40)
        {
            switch (opcode & 7)
            {
                case 0:
                    var input = bus.ReadPort(State.RegisterBc);
                    State.Memptr = (ushort)(State.RegisterBc + 1);

                    if (destinationCode != 6)
                    {
                        WriteRegister(destinationCode, input);
                    }

                    State.Flags = (byte)((State.Flags & Carry) | logicalFlags[input]);
                    flagsModified = true;
                    cycles += 4;
                    break;
                case 1:
                    byte output = 0;

                    if (destinationCode != 6)
                    {
                        output = ReadRegister(destinationCode);
                    }

                    bus.WritePort(State.RegisterBc, output);
                    State.Memptr = (ushort)(State.RegisterBc + 1);
                    cycles += 4;
                    break;
                case 2:
                    ArithmeticPair(ReadPair(pairCode), alternateOperation is false);
                    cycles += 7;
                    break;
                case 3:
                    var address = FetchWord();

                    if (alternateOperation)
                    {
                        WritePair(pairCode, ReadWord(address));
                    }
                    else
                    {
                        WriteWord(address, ReadPair(pairCode));
                    }

                    State.Memptr = (ushort)(address + 1);
                    cycles += 12;
                    break;
                case 4:
                    var operand = State.Accumulator;
                    State.Accumulator = 0;
                    Arithmetic(2, operand);
                    break;
                case 5:
                    State.ProgramCounter = Pop();
                    State.Memptr = State.ProgramCounter;
                    State.Iff1 = State.Iff2;
                    cycles += 6;

                    if (opcode == 0x4d)
                    {
                        bus.ReturnFromInterrupt();
                    }

                    break;
                case 6:
                    State.InterruptMode = destinationCode switch
                    {
                        2 or 6 => 1,
                        3 or 7 => 2,
                        _ => 0
                    };
                    break;
                case 7:
                    ExecuteSpecialLoad(destinationCode);
                    break;
            }

            return;
        }

        if ((opcode & 0xe4) == 0xa0)
        {
            ExecuteBlock(opcode);
        }
    }

    private void ExecuteSpecialLoad(int operation)
    {
        switch (operation)
        {
            case 0:
                State.InterruptVector = State.Accumulator;
                cycles++;
                break;
            case 1:
                State.Refresh = State.Accumulator;
                cycles++;
                break;
            case 2:
            case 3:
                State.Accumulator = operation switch
                {
                    2 => State.InterruptVector,
                    _ => State.Refresh
                };
                State.Flags = (byte)((State.Flags & Carry) |
                    (logicalFlags[State.Accumulator] & ~ParityOverflow));

                if (State.Iff2)
                {
                    State.Flags |= ParityOverflow;
                }

                State.InterruptParityPending = true;
                flagsModified = true;
                cycles++;
                break;
            case 4:
            case 5:
                var memoryValue = bus.ReadMemory(State.RegisterHl);
                var accumulator = State.Accumulator;
                byte result;

                if (operation == 4)
                {
                    result = (byte)((accumulator << 4) | (memoryValue >> 4));
                    State.Accumulator = (byte)((accumulator & 0xf0) | (memoryValue & 0x0f));
                }
                else
                {
                    result = (byte)((memoryValue << 4) | (accumulator & 0x0f));
                    State.Accumulator = (byte)((accumulator & 0xf0) | (memoryValue >> 4));
                }

                bus.WriteMemory(State.RegisterHl, result);
                State.Flags = (byte)((State.Flags & Carry) | logicalFlags[State.Accumulator]);
                State.Memptr = (ushort)(State.RegisterHl + 1);
                flagsModified = true;
                cycles += 10;
                break;
        }
    }
}
