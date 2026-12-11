namespace GenesisRecompiler.Comparator.Emulator.Z80;

public sealed partial class Z80Cpu
{
    private void ExecuteBase(int opcode)
    {
        var operationGroup = opcode >> 6;
        var destinationCode = (opcode >> 3) & 7;
        var sourceCode = opcode & 7;
        var pairCode = destinationCode >> 1;
        var alternateOperation = (destinationCode & 1) != 0;

        switch (operationGroup)
        {
            case 0:
                ExecuteLowGroup(sourceCode, destinationCode, pairCode, alternateOperation);
                break;
            case 1:
                LoadRegister(destinationCode, sourceCode);
                break;
            case 2:
                if (sourceCode == 6)
                {
                    var address = OperandAddress();
                    Arithmetic(destinationCode, bus.ReadMemory(address));
                    cycles += 3;

                    if (indexPrefix != 0)
                    {
                        cycles += 8;
                    }
                }
                else
                {
                    Arithmetic(destinationCode, ReadRegister(sourceCode));
                }

                break;
            case 3:
                ExecuteHighGroup(sourceCode, destinationCode, pairCode, alternateOperation);
                break;
        }
    }

    private void ExecuteLowGroup(int operation, int destinationCode, int pairCode, bool alternateOperation)
    {
        switch (operation)
        {
            case 0:
                ExecuteRelative(destinationCode);
                break;
            case 1:
                if (alternateOperation)
                {
                    AddPair(ReadPair(pairCode));
                    cycles += 7;
                }
                else
                {
                    WritePair(pairCode, FetchWord());
                    cycles += 6;
                }

                break;
            case 2:
                LoadIndirect(pairCode, alternateOperation);
                break;
            case 3:
                if (alternateOperation)
                {
                    WritePair(pairCode, (ushort)(ReadPair(pairCode) - 1));
                }
                else
                {
                    WritePair(pairCode, (ushort)(ReadPair(pairCode) + 1));
                }

                cycles += 2;
                break;
            case 4:
            case 5:
                if (destinationCode == 6)
                {
                    var address = OperandAddress();
                    bus.WriteMemory(address, IncrementByte(bus.ReadMemory(address), operation == 5));
                    cycles += 7;

                    if (indexPrefix != 0)
                    {
                        cycles += 8;
                    }
                }
                else
                {
                    WriteRegister(destinationCode, IncrementByte(ReadRegister(destinationCode), operation == 5));
                }

                break;
            case 6:
                if (destinationCode == 6)
                {
                    var address = OperandAddress();
                    bus.WriteMemory(address, FetchByte());
                    cycles += 6;

                    if (indexPrefix != 0)
                    {
                        cycles += 5;
                    }
                }
                else
                {
                    WriteRegister(destinationCode, FetchByte());
                    cycles += 3;
                }

                break;
            case 7:
                ExecuteAccumulator(destinationCode);
                break;
        }
    }

    private void ExecuteRelative(int operation)
    {
        if (operation == 0)
        {
            return;
        }

        if (operation == 1)
        {
            (State.AccumulatorFlags, State.AlternateAf) = (State.AlternateAf, State.AccumulatorFlags);
            return;
        }

        var displacement = (sbyte)FetchByte();
        cycles += 3;
        var takeBranch = true;

        if (operation == 2)
        {
            State.RegisterB--;
            cycles++;
            takeBranch = State.RegisterB != 0;
        }
        else if (operation >= 4)
        {
            takeBranch = Condition(operation - 4);
        }

        if (takeBranch)
        {
            State.ProgramCounter = (ushort)(State.ProgramCounter + displacement);
            State.Memptr = State.ProgramCounter;
            cycles += 5;
        }
    }

    private void LoadRegister(int destinationCode, int sourceCode)
    {
        if (destinationCode == 6 && sourceCode == 6)
        {
            State.Halted = true;
            return;
        }

        if (destinationCode == 6 || sourceCode == 6)
        {
            var address = OperandAddress();

            if (destinationCode == 6)
            {
                bus.WriteMemory(address, ReadRegister(sourceCode, false));
            }
            else
            {
                WriteRegister(destinationCode, bus.ReadMemory(address), false);
            }

            cycles += 3;

            if (indexPrefix != 0)
            {
                cycles += 8;
            }

            return;
        }

        WriteRegister(destinationCode, ReadRegister(sourceCode));
    }

    private void LoadIndirect(int pairCode, bool loadAccumulator)
    {
        var address = pairCode switch
        {
            0 => State.RegisterBc,
            1 => State.RegisterDe,
            _ => FetchWord()
        };

        if (pairCode == 2)
        {
            if (loadAccumulator)
            {
                IndexPair = ReadWord(address);
            }
            else
            {
                WriteWord(address, IndexPair);
            }

            State.Memptr = (ushort)(address + 1);
            cycles += 12;
            return;
        }

        if (loadAccumulator)
        {
            State.Accumulator = bus.ReadMemory(address);
            State.Memptr = (ushort)(address + 1);
        }
        else
        {
            bus.WriteMemory(address, State.Accumulator);
            State.Memptr = (ushort)((State.Accumulator << 8) | ((address + 1) & 0xff));
        }

        cycles += 3;

        if (pairCode == 3)
        {
            cycles += 6;
        }
    }

    private void ExecuteHighGroup(int operation, int destinationCode, int pairCode, bool alternateOperation)
    {
        switch (operation)
        {
            case 0:
                cycles++;

                if (Condition(destinationCode))
                {
                    State.ProgramCounter = Pop();
                    State.Memptr = State.ProgramCounter;
                    cycles += 6;
                }

                break;
            case 1:
                if (alternateOperation is false)
                {
                    WritePair(pairCode, Pop(), true);
                    cycles += 6;
                }
                else
                {
                    ExecutePairControl(pairCode);
                }

                break;
            case 2:
                var destination = FetchWord();
                State.Memptr = destination;
                cycles += 6;

                if (Condition(destinationCode))
                {
                    State.ProgramCounter = destination;
                }

                break;
            case 3:
                ExecuteControl(destinationCode);
                break;
            case 4:
                var callAddress = FetchWord();
                State.Memptr = callAddress;
                cycles += 6;

                if (Condition(destinationCode))
                {
                    Push(State.ProgramCounter);
                    State.ProgramCounter = callAddress;
                    cycles += 7;
                }

                break;
            case 5:
                if (alternateOperation is false)
                {
                    Push(ReadPair(pairCode, true));
                    cycles += 7;
                }
                else if (pairCode == 0)
                {
                    var address = FetchWord();
                    Push(State.ProgramCounter);
                    State.ProgramCounter = address;
                    State.Memptr = address;
                    cycles += 13;
                }

                break;
            case 6:
                Arithmetic(destinationCode, FetchByte());
                cycles += 3;
                break;
            case 7:
                Push(State.ProgramCounter);
                State.ProgramCounter = (ushort)(destinationCode * 8);
                State.Memptr = State.ProgramCounter;
                cycles += 7;
                break;
        }
    }

    private void ExecutePairControl(int operation)
    {
        switch (operation)
        {
            case 0:
                State.ProgramCounter = Pop();
                State.Memptr = State.ProgramCounter;
                cycles += 6;
                break;
            case 1:
                (State.RegisterBc, State.AlternateBc) = (State.AlternateBc, State.RegisterBc);
                (State.RegisterDe, State.AlternateDe) = (State.AlternateDe, State.RegisterDe);
                (State.RegisterHl, State.AlternateHl) = (State.AlternateHl, State.RegisterHl);
                break;
            case 2:
                State.ProgramCounter = IndexPair;
                break;
            case 3:
                State.StackPointer = IndexPair;
                cycles += 2;
                break;
        }
    }

    private void ExecuteControl(int operation)
    {
        switch (operation)
        {
            case 0:
                State.ProgramCounter = FetchWord();
                State.Memptr = State.ProgramCounter;
                cycles += 6;
                break;
            case 2:
                var outputPort = (ushort)((State.Accumulator << 8) | FetchByte());
                bus.WritePort(outputPort, State.Accumulator);
                State.Memptr = (ushort)((State.Accumulator << 8) | ((outputPort + 1) & 0xff));
                cycles += 7;
                break;
            case 3:
                var inputPort = (ushort)((State.Accumulator << 8) | FetchByte());
                State.Accumulator = bus.ReadPort(inputPort);
                State.Memptr = (ushort)(inputPort + 1);
                cycles += 7;
                break;
            case 4:
                var exchangedValue = ReadWord(State.StackPointer);
                bus.WriteMemory((ushort)(State.StackPointer + 1), (byte)(IndexPair >> 8));
                bus.WriteMemory(State.StackPointer, (byte)IndexPair);
                IndexPair = exchangedValue;
                State.Memptr = exchangedValue;
                cycles += 15;
                break;
            case 5:
                (State.RegisterDe, State.RegisterHl) = (State.RegisterHl, State.RegisterDe);
                break;
            case 6:
                State.Iff1 = false;
                State.Iff2 = false;
                break;
            case 7:
                State.Iff1 = true;
                State.Iff2 = true;
                State.EiDelay = true;
                break;
        }
    }
}
