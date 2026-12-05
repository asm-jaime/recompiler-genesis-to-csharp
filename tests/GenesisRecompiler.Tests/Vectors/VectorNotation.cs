using GenesisRecompiler.Decoding;

namespace GenesisRecompiler.Tests.Vectors;

public sealed class VectorNotation
{
    public string Text(string vectorName)
    {
        var words = vectorName.Split(' ');
        return string.Join(' ', words.Skip(1).Take(words.Length - 2));
    }

    public string Format(Instruction instruction)
    {
        var mnemonic = Mnemonic(instruction);
        var operands = Operands(instruction).ToList();
        if (operands.Count == 0)
        {
            return mnemonic;
        }

        return $"{mnemonic} {string.Join(", ", operands)}";
    }

    private string Mnemonic(Instruction instruction)
    {
        var size = instruction.Size switch
        {
            OperandSize.Byte => ".b",
            OperandSize.Word => ".w",
            OperandSize.Long => ".l",
            _ => ""
        };
        return instruction.Operation switch
        {
            Operation.AddDecimal => "ABCD",
            Operation.SubtractDecimal => "SBCD",
            Operation.NegateDecimal => "NBCD",
            Operation.Add or Operation.AddImmediate or Operation.AddQuick => "ADD" + size,
            Operation.AddAddress => "ADDA" + size,
            Operation.AddExtended => "ADDX" + size,
            Operation.Subtract or Operation.SubtractImmediate or Operation.SubtractQuick => "SUB" + size,
            Operation.SubtractAddress => "SUBA" + size,
            Operation.SubtractExtended => "SUBX" + size,
            Operation.And or Operation.AndImmediate => "AND" + size,
            Operation.Or or Operation.OrImmediate => "OR" + size,
            Operation.ExclusiveOr or Operation.ExclusiveOrImmediate => "EOR" + size,
            Operation.AndToConditionCodes => "ANDItoCCR",
            Operation.AndToStatus => "ANDItoSR",
            Operation.OrToConditionCodes => "ORItoCCR",
            Operation.OrToStatus => "ORItoSR",
            Operation.ExclusiveOrToConditionCodes => "EORItoCCR",
            Operation.ExclusiveOrToStatus => "EORItoSR",
            Operation.Compare or Operation.CompareImmediate or Operation.CompareMemory => "CMP" + size,
            Operation.CompareAddress => "CMPA" + size,
            Operation.ArithmeticShiftLeft => "ASL" + size,
            Operation.ArithmeticShiftRight => "ASR" + size,
            Operation.LogicalShiftLeft => "LSL" + size,
            Operation.LogicalShiftRight => "LSR" + size,
            Operation.RotateLeft => "ROL" + size,
            Operation.RotateRight => "ROR" + size,
            Operation.RotateExtendLeft => "ROXL" + size,
            Operation.RotateExtendRight => "ROXR" + size,
            Operation.BitTest => "BTST",
            Operation.BitChange => "BCHG",
            Operation.BitClear => "BCLR",
            Operation.BitSet => "BSET",
            Operation.Branch => "Bcc",
            Operation.BranchToSubroutine => "BSR",
            Operation.DecrementAndBranch => "DBcc",
            Operation.SetConditional => "Scc",
            Operation.Jump => "JMP",
            Operation.JumpToSubroutine => "JSR",
            Operation.Return => "RTS",
            Operation.ReturnAndRestore => "RTR",
            Operation.ReturnFromException => "RTE",
            Operation.Check => "CHK",
            Operation.Clear => "CLR" + size,
            Operation.Negate => "NEG" + size,
            Operation.NegateExtended => "NEGX" + size,
            Operation.Not => "NOT" + size,
            Operation.Test => "TST" + size,
            Operation.TestAndSet => "TAS",
            Operation.Extend => "EXT" + size,
            Operation.Swap => "SWAP",
            Operation.Exchange => "EXG",
            Operation.LoadEffectiveAddress => "LEA",
            Operation.PushEffectiveAddress => "PEA",
            Operation.Link => "LINK",
            Operation.Unlink => "UNLINK",
            Operation.Move => "MOVE" + size,
            Operation.MoveAddress => "MOVEA" + size,
            Operation.MoveQuick => "MOVE.q",
            Operation.MoveMultiple => "MOVEM" + size,
            Operation.MovePeripheral => "MOVEP" + size,
            Operation.MoveFromStatus => "MOVEfromSR",
            Operation.MoveToStatus => "MOVEtoSR",
            Operation.MoveToConditionCodes => "MOVEtoCCR",
            Operation.MoveToUserStack => "MOVEtoUSP",
            Operation.MoveFromUserStack => "MOVEfromUSP",
            Operation.MultiplyUnsigned => "MULU",
            Operation.MultiplySigned => "MULS",
            Operation.DivideUnsigned => "DIVU",
            Operation.DivideSigned => "DIVS",
            Operation.NoOperation => "NOP",
            Operation.Reset => "RESET",
            Operation.Stop => "STOP",
            Operation.Trap => "TRAP",
            Operation.TrapOnOverflow => "TRAPV",
            Operation.LineA => "ILLEGAL_LINEA",
            Operation.LineF => "ILLEGAL_LINEF",
            _ => "ILLEGAL"
        };
    }

    private IEnumerable<string> Operands(Instruction instruction)
    {
        switch (instruction.Operation)
        {
            case Operation.Branch or Operation.BranchToSubroutine:
                yield return instruction.Data.ToString();
                yield break;
            case Operation.Trap:
                yield return instruction.Data.ToString();
                yield break;
            case Operation.DecrementAndBranch:
                yield return Operand(instruction.Destination!, instruction.Operation);
                yield return "#";
                yield break;
            case Operation.MoveMultiple when instruction.Source is null:
                yield return "#";
                yield return Operand(instruction.Destination!, instruction.Operation);
                yield break;
            case Operation.MoveMultiple:
                yield return Operand(instruction.Source!, instruction.Operation);
                yield return "#";
                yield break;
        }

        if (instruction.Source is { } source)
        {
            yield return Operand(source, instruction.Operation);
        }

        if (instruction.Destination is { } destination)
        {
            yield return Operand(destination, instruction.Operation);
        }
    }

    private string Operand(Operand operand, Operation operation)
    {
        return operand.Mode switch
        {
            AddressingMode.DataRegister => $"D{operand.Register}",
            AddressingMode.AddressRegister => $"A{operand.Register}",
            AddressingMode.Indirect => $"(A{operand.Register})",
            AddressingMode.PostIncrement => $"(A{operand.Register})+",
            AddressingMode.PreDecrement => $"-(A{operand.Register})",
            AddressingMode.Displacement => $"(d16, A{operand.Register})",
            AddressingMode.Indexed => $"(d8, A{operand.Register}, Xn)",
            AddressingMode.AbsoluteShort => "(xxx).w",
            AddressingMode.AbsoluteLong => "(xxx).l",
            AddressingMode.ProgramDisplacement => "(d16, PC)",
            AddressingMode.ProgramIndexed => "(d8, PC, Xn)",
            _ => Immediate(operand, operation)
        };
    }

    private string Immediate(Operand operand, Operation operation)
    {
        return operation switch
        {
            Operation.AddQuick or Operation.SubtractQuick or Operation.ArithmeticShiftLeft or Operation.ArithmeticShiftRight
                or Operation.LogicalShiftLeft or Operation.LogicalShiftRight or Operation.RotateLeft or Operation.RotateRight
                or Operation.RotateExtendLeft or Operation.RotateExtendRight => operand.Value.ToString(),
            Operation.MoveQuick => ((int)operand.Value).ToString(),
            _ => "#"
        };
    }
}
