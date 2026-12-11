namespace GenesisRecompiler.Comparator.Emulator.Z80;

public sealed partial class Z80Cpu
{
    private void ExecuteBit(int opcode, bool indexed)
    {
        var operation = opcode >> 6;
        var bitNumber = (opcode >> 3) & 7;
        var registerCode = opcode & 7;
        var address = State.RegisterHl;
        var memoryOperand = indexed || registerCode == 6;
        byte operand;

        if (indexed)
        {
            address = indexedAddress;
            operand = bus.ReadMemory(address);
            cycles += 12;
        }
        else if (memoryOperand)
        {
            operand = bus.ReadMemory(address);
            cycles += 4;
        }
        else
        {
            operand = ReadRegister(registerCode, false);
        }

        if (operation == 1)
        {
            var flags = (State.Flags & Carry) | HalfCarry;

            if ((operand & (1 << bitNumber)) == 0)
            {
                flags |= Zero | ParityOverflow;
            }
            else if (bitNumber == 7)
            {
                flags |= Sign;
            }

            if (memoryOperand)
            {
                flags |= (State.Memptr >> 8) & (Flag3 | Flag5);
            }
            else
            {
                flags |= operand & (Flag3 | Flag5);
            }

            State.Flags = (byte)flags;
            flagsModified = true;
            return;
        }

        var result = operation switch
        {
            0 => Rotate(bitNumber, operand),
            2 => (byte)(operand & ~(1 << bitNumber)),
            _ => (byte)(operand | (1 << bitNumber))
        };

        if (memoryOperand)
        {
            bus.WriteMemory(address, result);
            cycles += 3;
        }

        if (registerCode != 6)
        {
            WriteRegister(registerCode, result, false);
        }
    }
}
