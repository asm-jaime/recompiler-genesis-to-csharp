namespace GenesisRecompiler.Decoding;

public interface IInstructionMemory
{
    ushort ReadWord(uint address);
}

public sealed class InstructionDecoder
{
    private const int DataRegisterModes = 1 << (int)AddressingMode.DataRegister;
    private const int AddressRegisterModes = 1 << (int)AddressingMode.AddressRegister;
    private const int ProgramModes = (1 << (int)AddressingMode.ProgramDisplacement) | (1 << (int)AddressingMode.ProgramIndexed);
    private const int ImmediateModes = 1 << (int)AddressingMode.Immediate;
    private const int IncrementModes = (1 << (int)AddressingMode.PostIncrement) | (1 << (int)AddressingMode.PreDecrement);
    private const int AllModes = (1 << 12) - 1;
    private const int DataModes = AllModes & ~AddressRegisterModes;
    private const int AlterableModes = AllModes & ~ProgramModes & ~ImmediateModes;
    private const int DataAlterableModes = DataModes & AlterableModes;
    private const int MemoryAlterableModes = AlterableModes & ~DataRegisterModes & ~AddressRegisterModes;
    private const int ControlModes = AllModes & ~DataRegisterModes & ~AddressRegisterModes & ~IncrementModes & ~ImmediateModes;
    private const int ControlAlterableModes = ControlModes & AlterableModes;

    public Instruction Decode(IInstructionMemory memory, uint address)
    {
        var reader = new InstructionReader(memory, address);
        var opcode = reader.Word();
        var instruction = (opcode >> 12) switch
        {
            0x0 => Immediate(reader, opcode),
            0x1 or 0x2 or 0x3 => Move(reader, opcode),
            0x4 => Miscellaneous(reader, opcode),
            0x5 => QuickOrConditional(reader, opcode),
            0x6 => Branch(reader, opcode),
            0x7 => MoveQuick(reader, opcode),
            0x8 => OrDivide(reader, opcode),
            0x9 => Arithmetic(reader, opcode, Operation.Subtract, Operation.SubtractAddress, Operation.SubtractExtended),
            0xA => Make(reader, Operation.LineA),
            0xB => CompareExclusiveOr(reader, opcode),
            0xC => AndMultiply(reader, opcode),
            0xD => Arithmetic(reader, opcode, Operation.Add, Operation.AddAddress, Operation.AddExtended),
            0xE => Shift(reader, opcode),
            _ => Make(reader, Operation.LineF)
        };
        if (instruction is null || reader.Invalid)
        {
            return new Instruction(address, 2, Operation.Illegal, Data: opcode);
        }

        return instruction with { Length = reader.Length };
    }

    private Instruction? Immediate(InstructionReader reader, int opcode)
    {
        var mode = (opcode >> 3) & 7;
        var register = opcode & 7;
        if ((opcode & 0x0138) == 0x0108)
        {
            var size = OperandSize.Word;
            if ((opcode & 0x40) != 0)
            {
                size = OperandSize.Long;
            }

            var memory = new Operand(AddressingMode.Displacement, register, (short)reader.Word());
            var data = Register(AddressingMode.DataRegister, opcode >> 9);
            if ((opcode & 0x80) != 0)
            {
                return Make(reader, Operation.MovePeripheral, size, data, memory);
            }

            return Make(reader, Operation.MovePeripheral, size, memory, data);
        }

        if ((opcode & 0x0100) != 0)
        {
            var operation = BitOperation(opcode);
            var allowed = DataAlterableModes;
            if (operation == Operation.BitTest)
            {
                allowed = DataModes;
            }

            var destination = Effective(reader, mode, register, OperandSize.Byte, allowed);
            return Make(reader, operation, BitSize(destination), Register(AddressingMode.DataRegister, opcode >> 9), destination);
        }

        var group = (opcode >> 9) & 7;
        if (group == 4)
        {
            var operation = BitOperation(opcode);
            var number = reader.Word() & 0xFF;
            var allowed = DataAlterableModes;
            if (operation == Operation.BitTest)
            {
                allowed = DataModes & ~ImmediateModes;
            }

            var destination = Effective(reader, mode, register, OperandSize.Byte, allowed);
            return Make(reader, operation, BitSize(destination), new Operand(AddressingMode.Immediate, Value: (uint)number), destination);
        }

        var operandSize = SizeOf(opcode >> 6);
        if (operandSize == OperandSize.None || group == 7)
        {
            return null;
        }

        if (mode == 7 && register == 4 && group is 0 or 1 or 5)
        {
            var statusOperation = (group, operandSize) switch
            {
                (0, OperandSize.Byte) => Operation.OrToConditionCodes,
                (0, OperandSize.Word) => Operation.OrToStatus,
                (1, OperandSize.Byte) => Operation.AndToConditionCodes,
                (1, OperandSize.Word) => Operation.AndToStatus,
                (5, OperandSize.Byte) => Operation.ExclusiveOrToConditionCodes,
                (5, OperandSize.Word) => Operation.ExclusiveOrToStatus,
                _ => Operation.Illegal
            };
            if (statusOperation == Operation.Illegal)
            {
                return null;
            }

            var value = reader.Word();
            if (operandSize == OperandSize.Byte)
            {
                value &= 0xFF;
            }

            return Make(reader, statusOperation, operandSize, new Operand(AddressingMode.Immediate, Value: (uint)value));
        }

        var immediate = ImmediateOperand(reader, operandSize);
        var operationOf = group switch
        {
            0 => Operation.OrImmediate,
            1 => Operation.AndImmediate,
            2 => Operation.SubtractImmediate,
            3 => Operation.AddImmediate,
            5 => Operation.ExclusiveOrImmediate,
            _ => Operation.CompareImmediate
        };
        var target = Effective(reader, mode, register, operandSize, DataAlterableModes);
        return Make(reader, operationOf, operandSize, immediate, target);
    }

    private Instruction? Move(InstructionReader reader, int opcode)
    {
        var size = (opcode >> 12) switch
        {
            1 => OperandSize.Byte,
            3 => OperandSize.Word,
            _ => OperandSize.Long
        };
        var sourceModes = AllModes;
        if (size == OperandSize.Byte)
        {
            sourceModes = DataModes;
        }

        var source = Effective(reader, (opcode >> 3) & 7, opcode & 7, size, sourceModes);
        var destinationMode = (opcode >> 6) & 7;
        if (destinationMode == 1)
        {
            if (size == OperandSize.Byte)
            {
                return null;
            }

            return Make(reader, Operation.MoveAddress, size, source, Register(AddressingMode.AddressRegister, opcode >> 9));
        }

        var destination = Effective(reader, destinationMode, (opcode >> 9) & 7, size, DataAlterableModes);
        return Make(reader, Operation.Move, size, source, destination);
    }

    private Instruction? Miscellaneous(InstructionReader reader, int opcode)
    {
        var mode = (opcode >> 3) & 7;
        var register = opcode & 7;
        switch (opcode)
        {
            case 0x4AFC:
                return null;
            case 0x4E70:
                return Make(reader, Operation.Reset);
            case 0x4E71:
                return Make(reader, Operation.NoOperation);
            case 0x4E72:
                return Make(reader, Operation.Stop, OperandSize.Word, new Operand(AddressingMode.Immediate, Value: (uint)reader.Word()));
            case 0x4E73:
                return Make(reader, Operation.ReturnFromException);
            case 0x4E75:
                return Make(reader, Operation.Return);
            case 0x4E76:
                return Make(reader, Operation.TrapOnOverflow);
            case 0x4E77:
                return Make(reader, Operation.ReturnAndRestore);
        }

        return (opcode & 0xFFF8) switch
        {
            0x4E40 or 0x4E48 => Make(reader, Operation.Trap) with { Data = opcode & 15 },
            0x4E50 => Make(reader, Operation.Link, OperandSize.Word, Register(AddressingMode.AddressRegister, register),
                new Operand(AddressingMode.Immediate, Value: (uint)(short)reader.Word())),
            0x4E58 => Make(reader, Operation.Unlink, OperandSize.None, Register(AddressingMode.AddressRegister, register)),
            0x4E60 => Make(reader, Operation.MoveToUserStack, OperandSize.Long, Register(AddressingMode.AddressRegister, register)),
            0x4E68 => Make(reader, Operation.MoveFromUserStack, OperandSize.Long, null, Register(AddressingMode.AddressRegister, register)),
            0x4840 => Make(reader, Operation.Swap, OperandSize.Long, null, Register(AddressingMode.DataRegister, register)),
            0x4880 => Make(reader, Operation.Extend, OperandSize.Word, null, Register(AddressingMode.DataRegister, register)),
            0x48C0 => Make(reader, Operation.Extend, OperandSize.Long, null, Register(AddressingMode.DataRegister, register)),
            _ => MiscellaneousEffective(reader, opcode, mode, register)
        };
    }

    private Instruction? MiscellaneousEffective(InstructionReader reader, int opcode, int mode, int register)
    {
        if ((opcode & 0xF1C0) == 0x41C0)
        {
            return Make(reader, Operation.LoadEffectiveAddress, OperandSize.Long, Effective(reader, mode, register, OperandSize.Long, ControlModes),
                Register(AddressingMode.AddressRegister, opcode >> 9));
        }

        if ((opcode & 0xF1C0) == 0x4180)
        {
            return Make(reader, Operation.Check, OperandSize.Word, Effective(reader, mode, register, OperandSize.Word, DataModes),
                Register(AddressingMode.DataRegister, opcode >> 9)) with { Data = opcode };
        }

        if ((opcode & 0xFB80) == 0x4880)
        {
            var size = OperandSize.Word;
            if ((opcode & 0x40) != 0)
            {
                size = OperandSize.Long;
            }

            var mask = reader.Word();
            if ((opcode & 0x0400) != 0)
            {
                var source = Effective(reader, mode, register, size, ControlModes | (1 << (int)AddressingMode.PostIncrement));
                return Make(reader, Operation.MoveMultiple, size, source) with { Data = mask };
            }

            var destination = Effective(reader, mode, register, size, ControlAlterableModes | (1 << (int)AddressingMode.PreDecrement));
            return Make(reader, Operation.MoveMultiple, size, null, destination) with { Data = mask };
        }

        return (opcode & 0xFFC0) switch
        {
            0x40C0 => Make(reader, Operation.MoveFromStatus, OperandSize.Word, null, Effective(reader, mode, register, OperandSize.Word, DataAlterableModes)),
            0x44C0 => Make(reader, Operation.MoveToConditionCodes, OperandSize.Word, Effective(reader, mode, register, OperandSize.Word, DataModes)),
            0x46C0 => Make(reader, Operation.MoveToStatus, OperandSize.Word, Effective(reader, mode, register, OperandSize.Word, DataModes)),
            0x4800 => Make(reader, Operation.NegateDecimal, OperandSize.Byte, null, Effective(reader, mode, register, OperandSize.Byte, DataAlterableModes)),
            0x4840 => Make(reader, Operation.PushEffectiveAddress, OperandSize.Long, Effective(reader, mode, register, OperandSize.Long, ControlModes)),
            0x4AC0 => Make(reader, Operation.TestAndSet, OperandSize.Byte, null, Effective(reader, mode, register, OperandSize.Byte, DataAlterableModes)),
            0x4E80 => Make(reader, Operation.JumpToSubroutine, OperandSize.None, Effective(reader, mode, register, OperandSize.Long, ControlModes)),
            0x4EC0 => Make(reader, Operation.Jump, OperandSize.None, Effective(reader, mode, register, OperandSize.Long, ControlModes)),
            _ => SizedMiscellaneous(reader, opcode, mode, register)
        };
    }

    private Instruction? SizedMiscellaneous(InstructionReader reader, int opcode, int mode, int register)
    {
        var size = SizeOf(opcode >> 6);
        if (size == OperandSize.None)
        {
            return null;
        }

        var operation = (opcode & 0xFF00) switch
        {
            0x4000 => Operation.NegateExtended,
            0x4200 => Operation.Clear,
            0x4400 => Operation.Negate,
            0x4600 => Operation.Not,
            0x4A00 => Operation.Test,
            _ => Operation.Illegal
        };
        if (operation == Operation.Illegal)
        {
            return null;
        }

        return Make(reader, operation, size, null, Effective(reader, mode, register, size, DataAlterableModes));
    }

    private Instruction? QuickOrConditional(InstructionReader reader, int opcode)
    {
        var mode = (opcode >> 3) & 7;
        var register = opcode & 7;
        var condition = (Condition)((opcode >> 8) & 15);
        var size = SizeOf(opcode >> 6);
        if (size == OperandSize.None)
        {
            if (mode == 1)
            {
                var extension = reader.Address;
                var displacement = (short)reader.Word();
                return Make(reader, Operation.DecrementAndBranch, OperandSize.Word, null, Register(AddressingMode.DataRegister, register)) with
                {
                    Condition = condition,
                    Target = (uint)(extension + displacement)
                };
            }

            return Make(reader, Operation.SetConditional, OperandSize.Byte, null, Effective(reader, mode, register, OperandSize.Byte, DataAlterableModes)) with
            {
                Condition = condition
            };
        }

        var quick = (opcode >> 9) & 7;
        if (quick == 0)
        {
            quick = 8;
        }

        var allowed = AlterableModes;
        if (size == OperandSize.Byte)
        {
            allowed = DataAlterableModes;
        }

        var operation = Operation.AddQuick;
        if ((opcode & 0x100) != 0)
        {
            operation = Operation.SubtractQuick;
        }

        return Make(reader, operation, size, new Operand(AddressingMode.Immediate, Value: (uint)quick), Effective(reader, mode, register, size, allowed));
    }

    private Instruction Branch(InstructionReader reader, int opcode)
    {
        var condition = (Condition)((opcode >> 8) & 15);
        var origin = reader.Address;
        int displacement = (sbyte)(opcode & 0xFF);
        if (displacement == 0)
        {
            displacement = (short)reader.Word();
        }

        var operation = Operation.Branch;
        if (condition == Condition.False)
        {
            operation = Operation.BranchToSubroutine;
            condition = Condition.True;
        }

        return Make(reader, operation) with { Condition = condition, Target = (uint)(origin + displacement), Data = displacement };
    }

    private Instruction? MoveQuick(InstructionReader reader, int opcode)
    {
        if ((opcode & 0x100) != 0)
        {
            return null;
        }

        return Make(reader, Operation.MoveQuick, OperandSize.Long, new Operand(AddressingMode.Immediate, Value: (uint)(sbyte)(opcode & 0xFF)),
            Register(AddressingMode.DataRegister, opcode >> 9));
    }

    private Instruction? OrDivide(InstructionReader reader, int opcode)
    {
        var mode = (opcode >> 3) & 7;
        var register = opcode & 7;
        var data = Register(AddressingMode.DataRegister, opcode >> 9);
        switch (opcode & 0x1C0)
        {
            case 0xC0:
                return Make(reader, Operation.DivideUnsigned, OperandSize.Word, Effective(reader, mode, register, OperandSize.Word, DataModes), data);
            case 0x1C0:
                return Make(reader, Operation.DivideSigned, OperandSize.Word, Effective(reader, mode, register, OperandSize.Word, DataModes), data);
        }

        if ((opcode & 0x1F0) == 0x100)
        {
            return Decimal(reader, opcode, Operation.SubtractDecimal);
        }

        return Logical(reader, opcode, Operation.Or);
    }

    private Instruction? AndMultiply(InstructionReader reader, int opcode)
    {
        var mode = (opcode >> 3) & 7;
        var register = opcode & 7;
        var data = Register(AddressingMode.DataRegister, opcode >> 9);
        switch (opcode & 0x1C0)
        {
            case 0xC0:
                return Make(reader, Operation.MultiplyUnsigned, OperandSize.Word, Effective(reader, mode, register, OperandSize.Word, DataModes), data);
            case 0x1C0:
                return Make(reader, Operation.MultiplySigned, OperandSize.Word, Effective(reader, mode, register, OperandSize.Word, DataModes), data);
        }

        if ((opcode & 0x1F0) == 0x100)
        {
            return Decimal(reader, opcode, Operation.AddDecimal);
        }

        var exchange = (opcode & 0x1F8) switch
        {
            0x140 => (AddressingMode.DataRegister, AddressingMode.DataRegister),
            0x148 => (AddressingMode.AddressRegister, AddressingMode.AddressRegister),
            0x188 => (AddressingMode.DataRegister, AddressingMode.AddressRegister),
            _ => ((AddressingMode, AddressingMode)?)null
        };
        if (exchange is { } modes)
        {
            return Make(reader, Operation.Exchange, OperandSize.Long, Register(modes.Item1, opcode >> 9), Register(modes.Item2, register));
        }

        return Logical(reader, opcode, Operation.And);
    }

    private Instruction? Decimal(InstructionReader reader, int opcode, Operation operation)
    {
        var mode = AddressingMode.DataRegister;
        if ((opcode & 8) != 0)
        {
            mode = AddressingMode.PreDecrement;
        }

        return Make(reader, operation, OperandSize.Byte, Register(mode, opcode), Register(mode, opcode >> 9));
    }

    private Instruction? Logical(InstructionReader reader, int opcode, Operation operation)
    {
        var mode = (opcode >> 3) & 7;
        var register = opcode & 7;
        var size = SizeOf(opcode >> 6);
        var data = Register(AddressingMode.DataRegister, opcode >> 9);
        if ((opcode & 0x100) == 0)
        {
            return Make(reader, operation, size, Effective(reader, mode, register, size, DataModes), data);
        }

        return Make(reader, operation, size, data, Effective(reader, mode, register, size, MemoryAlterableModes));
    }

    private Instruction? Arithmetic(InstructionReader reader, int opcode, Operation operation, Operation addressOperation, Operation extendedOperation)
    {
        var mode = (opcode >> 3) & 7;
        var register = opcode & 7;
        var opmode = (opcode >> 6) & 7;
        if (opmode is 3 or 7)
        {
            var addressSize = OperandSize.Word;
            if (opmode == 7)
            {
                addressSize = OperandSize.Long;
            }

            return Make(reader, addressOperation, addressSize, Effective(reader, mode, register, addressSize, AllModes),
                Register(AddressingMode.AddressRegister, opcode >> 9));
        }

        var size = SizeOf(opmode);
        if ((opcode & 0x130) == 0x100)
        {
            var extendedMode = AddressingMode.DataRegister;
            if ((opcode & 8) != 0)
            {
                extendedMode = AddressingMode.PreDecrement;
            }

            return Make(reader, extendedOperation, size, Register(extendedMode, opcode), Register(extendedMode, opcode >> 9));
        }

        var data = Register(AddressingMode.DataRegister, opcode >> 9);
        if ((opcode & 0x100) == 0)
        {
            var sourceModes = AllModes;
            if (size == OperandSize.Byte)
            {
                sourceModes = DataModes;
            }

            return Make(reader, operation, size, Effective(reader, mode, register, size, sourceModes), data);
        }

        return Make(reader, operation, size, data, Effective(reader, mode, register, size, MemoryAlterableModes));
    }

    private Instruction? CompareExclusiveOr(InstructionReader reader, int opcode)
    {
        var mode = (opcode >> 3) & 7;
        var register = opcode & 7;
        var opmode = (opcode >> 6) & 7;
        if (opmode is 3 or 7)
        {
            var addressSize = OperandSize.Word;
            if (opmode == 7)
            {
                addressSize = OperandSize.Long;
            }

            return Make(reader, Operation.CompareAddress, addressSize, Effective(reader, mode, register, addressSize, AllModes),
                Register(AddressingMode.AddressRegister, opcode >> 9));
        }

        var size = SizeOf(opmode);
        var data = Register(AddressingMode.DataRegister, opcode >> 9);
        if (opmode < 3)
        {
            var sourceModes = AllModes;
            if (size == OperandSize.Byte)
            {
                sourceModes = DataModes;
            }

            return Make(reader, Operation.Compare, size, Effective(reader, mode, register, size, sourceModes), data);
        }

        if (mode == 1)
        {
            return Make(reader, Operation.CompareMemory, size, Register(AddressingMode.PostIncrement, register), Register(AddressingMode.PostIncrement, opcode >> 9));
        }

        return Make(reader, Operation.ExclusiveOr, size, data, Effective(reader, mode, register, size, DataAlterableModes));
    }

    private Instruction? Shift(InstructionReader reader, int opcode)
    {
        var left = (opcode & 0x100) != 0;
        var size = SizeOf(opcode >> 6);
        if (size == OperandSize.None)
        {
            if ((opcode & 0x800) != 0)
            {
                return null;
            }

            return Make(reader, ShiftOperation((opcode >> 9) & 3, left), OperandSize.Word, null,
                Effective(reader, (opcode >> 3) & 7, opcode & 7, OperandSize.Word, MemoryAlterableModes));
        }

        Operand count;
        if ((opcode & 0x20) != 0)
        {
            count = Register(AddressingMode.DataRegister, opcode >> 9);
        }
        else
        {
            var quick = (opcode >> 9) & 7;
            if (quick == 0)
            {
                quick = 8;
            }

            count = new Operand(AddressingMode.Immediate, Value: (uint)quick);
        }

        return Make(reader, ShiftOperation((opcode >> 3) & 3, left), size, count, Register(AddressingMode.DataRegister, opcode));
    }

    private Operation ShiftOperation(int kind, bool left)
    {
        return (kind, left) switch
        {
            (0, true) => Operation.ArithmeticShiftLeft,
            (0, false) => Operation.ArithmeticShiftRight,
            (1, true) => Operation.LogicalShiftLeft,
            (1, false) => Operation.LogicalShiftRight,
            (2, true) => Operation.RotateExtendLeft,
            (2, false) => Operation.RotateExtendRight,
            (3, true) => Operation.RotateLeft,
            _ => Operation.RotateRight
        };
    }

    private Operation BitOperation(int opcode)
    {
        return ((opcode >> 6) & 3) switch
        {
            0 => Operation.BitTest,
            1 => Operation.BitChange,
            2 => Operation.BitClear,
            _ => Operation.BitSet
        };
    }

    private OperandSize BitSize(Operand? destination)
    {
        if (destination is { Mode: AddressingMode.DataRegister })
        {
            return OperandSize.Long;
        }

        return OperandSize.Byte;
    }

    private OperandSize SizeOf(int bits)
    {
        return (bits & 3) switch
        {
            0 => OperandSize.Byte,
            1 => OperandSize.Word,
            2 => OperandSize.Long,
            _ => OperandSize.None
        };
    }

    private Operand Register(AddressingMode mode, int register)
    {
        return new Operand(mode, register & 7);
    }

    private Operand ImmediateOperand(InstructionReader reader, OperandSize size)
    {
        return size switch
        {
            OperandSize.Byte => new Operand(AddressingMode.Immediate, Value: (uint)(reader.Word() & 0xFF)),
            OperandSize.Word => new Operand(AddressingMode.Immediate, Value: (uint)reader.Word()),
            _ => new Operand(AddressingMode.Immediate, Value: reader.Long())
        };
    }

    private Operand? Effective(InstructionReader reader, int mode, int register, OperandSize size, int allowed)
    {
        var operand = (mode, register) switch
        {
            (0, _) => new Operand(AddressingMode.DataRegister, register),
            (1, _) => new Operand(AddressingMode.AddressRegister, register),
            (2, _) => new Operand(AddressingMode.Indirect, register),
            (3, _) => new Operand(AddressingMode.PostIncrement, register),
            (4, _) => new Operand(AddressingMode.PreDecrement, register),
            (5, _) => new Operand(AddressingMode.Displacement, register, (short)reader.Word()),
            (6, _) => Indexed(reader, AddressingMode.Indexed, register),
            (7, 0) => new Operand(AddressingMode.AbsoluteShort, Value: (uint)(short)reader.Word()),
            (7, 1) => new Operand(AddressingMode.AbsoluteLong, Value: reader.Long()),
            (7, 2) => ProgramDisplacement(reader),
            (7, 3) => Indexed(reader, AddressingMode.ProgramIndexed, 0),
            (7, 4) when size != OperandSize.None => ImmediateOperand(reader, size),
            _ => null
        };
        if (operand is null || (allowed & (1 << (int)operand.Mode)) == 0)
        {
            reader.Invalid = true;
            return null;
        }

        return operand;
    }

    private Operand ProgramDisplacement(InstructionReader reader)
    {
        var extension = reader.Address;
        var displacement = (short)reader.Word();
        return new Operand(AddressingMode.ProgramDisplacement, 0, displacement, Value: (uint)(extension + displacement));
    }

    private Operand Indexed(InstructionReader reader, AddressingMode mode, int register)
    {
        var extension = reader.Address;
        var word = reader.Word();
        var displacement = (sbyte)(word & 0xFF);
        var index = (word >> 12) & 15;
        var longIndex = (word & 0x800) != 0;
        var value = 0u;
        if (mode == AddressingMode.ProgramIndexed)
        {
            value = (uint)(extension + displacement);
        }

        return new Operand(mode, register, displacement, index, longIndex, value);
    }

    private Instruction Make(InstructionReader reader, Operation operation, OperandSize size = OperandSize.None, Operand? source = null, Operand? destination = null)
    {
        return new Instruction(reader.Start, 0, operation, size, source, destination);
    }

    private sealed class InstructionReader(IInstructionMemory memory, uint start)
    {
        public uint Start => start;

        public uint Address { get; private set; } = start;

        public int Length => (int)(Address - start);

        public bool Invalid { get; set; }

        public int Word()
        {
            var value = memory.ReadWord(Address);
            Address += 2;
            return value;
        }

        public uint Long()
        {
            var high = (uint)Word();
            return (high << 16) | (uint)Word();
        }
    }
}
