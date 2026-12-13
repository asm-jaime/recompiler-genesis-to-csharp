using GenesisRecompiler.Decoding;
using GenesisRecompiler.Discovery;

namespace GenesisRecompiler.Writing;

public interface IControlTransfer
{
    IEnumerable<string> Jump(uint target);

    IEnumerable<string> JumpTo(string targetExpression);

    IEnumerable<string> Call(uint target, uint returnAddress);

    IEnumerable<string> CallTo(string targetExpression, uint returnAddress);

    IEnumerable<string> HandleException(string targetExpression, uint returnAddress);

    IEnumerable<string> Return(string machineStatement);

    IEnumerable<string> FallThrough(uint next);
}

public sealed class RecompilerGap(Instruction instruction, string reason)
    : Exception($"{instruction.Address:X6} {instruction.Operation} is not recompiled: {reason}")
{
    public Instruction Instruction => instruction;
}

public sealed class InstructionWriter(string machine, IReadOnlyDictionary<Operand, string>? locations = null)
{
    private const uint DataPort = 0xC00000;
    private readonly VideoPortNames videoPorts = new();
    private readonly VideoCommandNames videoCommands = new();

    public IReadOnlyList<string> Write(Instruction instruction, IControlTransfer transfer)
    {
        return Write(instruction, transfer, new AddressRegisterValues());
    }

    public IReadOnlyList<string> Write(Instruction instruction, IControlTransfer transfer, AddressRegisterValues registers)
    {
        if (instruction.Operation is Operation.Branch or Operation.BranchToSubroutine or Operation.DecrementAndBranch && (instruction.Target & 1) != 0)
        {
            throw new RecompilerGap(instruction, $"it branches to the odd address {instruction.Target:X6}");
        }

        if (instruction.Operation is Operation.Jump or Operation.JumpToSubroutine && StaticTarget(instruction.Source!) is { } fixedTarget && (fixedTarget & 1) != 0)
        {
            throw new RecompilerGap(instruction, $"it jumps to the odd address {fixedTarget:X6}");
        }

        var statements = new List<string>();
        switch (instruction.Operation)
        {
            case Operation.Branch when instruction.Condition == Condition.True:
                statements.AddRange(transfer.Jump(instruction.Target));
                return statements;
            case Operation.Branch:
                statements.Add($"if ({machine}.Condition(RecompiledCondition.{instruction.Condition}))");
                statements.Add("{");
                statements.AddRange(transfer.Jump(instruction.Target).Select(Indent));
                statements.Add("}");
                statements.AddRange(transfer.FallThrough(instruction.Next));
                return statements;
            case Operation.DecrementAndBranch:
                statements.Add($"if ({machine}.DecrementAndBranch(RecompiledCondition.{instruction.Condition}, {instruction.Destination!.Register}))");
                statements.Add("{");
                statements.AddRange(transfer.Jump(instruction.Target).Select(Indent));
                statements.Add("}");
                statements.AddRange(transfer.FallThrough(instruction.Next));
                return statements;
            case Operation.BranchToSubroutine:
                statements.AddRange(transfer.Call(instruction.Target, instruction.Next));
                statements.AddRange(transfer.FallThrough(instruction.Next));
                return statements;
            case Operation.JumpToSubroutine when StaticTarget(instruction.Source!) is { } called:
                statements.AddRange(transfer.Call(called, instruction.Next));
                statements.AddRange(transfer.FallThrough(instruction.Next));
                return statements;
            case Operation.JumpToSubroutine:
                statements.AddRange(transfer.CallTo($"{machine}.InstructionAddress({Location(instruction.Source!, OperandSize.None)}.Address)", instruction.Next));
                statements.AddRange(transfer.FallThrough(instruction.Next));
                return statements;
            case Operation.Jump when StaticTarget(instruction.Source!) is { } jumped:
                statements.AddRange(transfer.Jump(jumped));
                return statements;
            case Operation.Jump:
                statements.AddRange(transfer.JumpTo($"{machine}.InstructionAddress({Location(instruction.Source!, OperandSize.None)}.Address)"));
                return statements;
            case Operation.Return:
                statements.AddRange(transfer.Return($"{machine}.Return();"));
                return statements;
            case Operation.ReturnAndRestore:
                statements.AddRange(transfer.Return($"{machine}.ReturnAndRestoreConditionCodes();"));
                return statements;
            case Operation.ReturnFromException:
                statements.AddRange(transfer.Return($"{machine}.ReturnFromException();"));
                return statements;
            case Operation.Check:
                statements.Add("{");
                statements.AddRange(CheckBounds(instruction, transfer).Select(Indent));
                statements.Add("}");
                statements.AddRange(transfer.FallThrough(instruction.Next));
                return statements;
            case Operation.Trap:
                statements.AddRange(transfer.HandleException($"{machine}.EnterException({32 + instruction.Data}, 0x{instruction.Next:X})", instruction.Next));
                statements.AddRange(transfer.FallThrough(instruction.Next));
                return statements;
            case Operation.TrapOnOverflow:
                statements.Add($"if ({machine}.Condition(RecompiledCondition.OverflowSet))");
                statements.Add("{");
                statements.AddRange(transfer.HandleException($"{machine}.EnterException(7, 0x{instruction.Next:X})", instruction.Next).Select(Indent));
                statements.Add("}");
                statements.AddRange(transfer.FallThrough(instruction.Next));
                return statements;
        }

        statements.AddRange(Plain(instruction, registers));
        statements.AddRange(transfer.FallThrough(instruction.Next));
        return statements;
    }

    public uint? StaticTarget(Operand operand)
    {
        return operand.Mode switch
        {
            AddressingMode.AbsoluteShort or AddressingMode.AbsoluteLong => operand.Value & 0xFFFFFF,
            AddressingMode.ProgramDisplacement => operand.Value & 0xFFFFFF,
            _ => null
        };
    }

    private IEnumerable<string> Plain(Instruction instruction, AddressRegisterValues registers)
    {
        var size = instruction.Size;
        var source = instruction.Source;
        var destination = instruction.Destination;
        return instruction.Operation switch
        {
            Operation.NoOperation => [],
            Operation.Move when SoundWrite(instruction, registers) is { } sound => [sound],
            Operation.Move when VideoCommand(instruction, registers) is { } command => [command],
            Operation.Move when VideoData(instruction, registers) is { } write => [write],
            Operation.Move => [$"{machine}.Move({Size(size)}, {Location(source!, size)}, {Location(destination!, size)});"],
            Operation.MovePeripheral => [Binary("MovePeripheral", instruction)],
            Operation.MoveAddress when source is { Mode: AddressingMode.Immediate } && size == OperandSize.Long && PortName(source.Value) is { } port =>
                [$"{machine}.MoveAddress({Size(size)}, {machine}.Immediate({port}), {destination!.Register});"],
            Operation.MoveAddress => [$"{machine}.MoveAddress({Size(size)}, {Location(source!, size)}, {destination!.Register});"],
            Operation.MoveQuick => [$"{machine}.MoveQuick({(int)source!.Value}, {destination!.Register});"],
            Operation.LoadEffectiveAddress => [$"{machine}.LoadEffectiveAddress({Location(source!, OperandSize.None)}, {destination!.Register});"],
            Operation.PushEffectiveAddress => [$"{machine}.PushEffectiveAddress({Location(source!, OperandSize.None)});"],
            Operation.Add or Operation.AddImmediate or Operation.AddQuick => [Arithmetic("Add", instruction)],
            Operation.Subtract or Operation.SubtractImmediate or Operation.SubtractQuick => [Arithmetic("Subtract", instruction)],
            Operation.AddAddress => [$"{machine}.AddAddress({Size(size)}, {Location(source!, size)}, {destination!.Register});"],
            Operation.SubtractAddress => [$"{machine}.SubtractAddress({Size(size)}, {Location(source!, size)}, {destination!.Register});"],
            Operation.AddExtended => [Binary("AddExtended", instruction)],
            Operation.SubtractExtended => [Binary("SubtractExtended", instruction)],
            Operation.AddDecimal or Operation.SubtractDecimal =>
                [$"{machine}.{instruction.Operation}({Location(source!, size)}, {Location(destination!, size)});"],
            Operation.Compare or Operation.CompareImmediate or Operation.CompareMemory => [Binary("Compare", instruction)],
            Operation.CompareAddress => [$"{machine}.CompareAddress({Size(size)}, {Location(source!, size)}, {destination!.Register});"],
            Operation.And or Operation.AndImmediate => [Binary("And", instruction)],
            Operation.Or or Operation.OrImmediate => [Binary("Or", instruction)],
            Operation.ExclusiveOr or Operation.ExclusiveOrImmediate => [Binary("ExclusiveOr", instruction)],
            Operation.AndToStatus => [$"{machine}.AndStatus(0x{source!.Value & 0xFFFF:X});"],
            Operation.OrToStatus => [$"{machine}.OrStatus(0x{source!.Value & 0xFFFF:X});"],
            Operation.ExclusiveOrToStatus => [$"{machine}.ExclusiveOrStatus(0x{source!.Value & 0xFFFF:X});"],
            Operation.AndToConditionCodes => [$"{machine}.AndConditionCodes(0x{source!.Value & 0xFF:X});"],
            Operation.OrToConditionCodes => [$"{machine}.OrConditionCodes(0x{source!.Value & 0xFF:X});"],
            Operation.ExclusiveOrToConditionCodes => [$"{machine}.ExclusiveOrConditionCodes(0x{source!.Value & 0xFF:X});"],
            Operation.Clear => [Unary("Clear", instruction)],
            Operation.Test => [Unary("Test", instruction)],
            Operation.Negate => [Unary("Negate", instruction)],
            Operation.NegateExtended => [Unary("NegateExtended", instruction)],
            Operation.NegateDecimal => [$"{machine}.NegateDecimal({Location(destination!, size)});"],
            Operation.Not => [Unary("Not", instruction)],
            Operation.TestAndSet => [$"{machine}.TestAndSet({Location(destination!, OperandSize.Byte)});"],
            Operation.Extend => [$"{machine}.Extend({Size(size)}, {destination!.Register});"],
            Operation.Swap => [$"{machine}.Swap({destination!.Register});"],
            Operation.Exchange => [$"{machine}.Exchange({RegisterIndex(source!)}, {RegisterIndex(destination!)});"],
            Operation.SetConditional => [$"{machine}.SetConditional(RecompiledCondition.{instruction.Condition}, {Location(destination!, OperandSize.Byte)});"],
            Operation.ArithmeticShiftLeft or Operation.ArithmeticShiftRight or Operation.LogicalShiftLeft or Operation.LogicalShiftRight
                or Operation.RotateLeft or Operation.RotateRight or Operation.RotateExtendLeft or Operation.RotateExtendRight => [Shift(instruction)],
            Operation.BitTest => [BitOperation("Test", instruction)],
            Operation.BitChange => [BitOperation("Change", instruction)],
            Operation.BitClear => [BitOperation("Clear", instruction)],
            Operation.BitSet => [BitOperation("Set", instruction)],
            Operation.MultiplyUnsigned => [$"{machine}.MultiplyUnsigned({Location(source!, OperandSize.Word)}, {destination!.Register});"],
            Operation.MultiplySigned => [$"{machine}.MultiplySigned({Location(source!, OperandSize.Word)}, {destination!.Register});"],
            Operation.DivideUnsigned => [$"{machine}.DivideUnsigned({Location(source!, OperandSize.Word)}, {destination!.Register});"],
            Operation.DivideSigned => [$"{machine}.DivideSigned({Location(source!, OperandSize.Word)}, {destination!.Register});"],
            Operation.Link => [$"{machine}.Link({source!.Register}, {(int)destination!.Value});"],
            Operation.Unlink => [$"{machine}.Unlink({source!.Register});"],
            Operation.MoveMultiple => [MoveMultiple(instruction)],
            Operation.MoveFromStatus => [$"{machine}.MoveFromStatus({Location(destination!, OperandSize.Word)});"],
            Operation.MoveToStatus => [$"{machine}.MoveToStatus({Location(source!, OperandSize.Word)});"],
            Operation.MoveToConditionCodes => [$"{machine}.MoveToConditionCodes({Location(source!, OperandSize.Word)});"],
            Operation.MoveToUserStack => [$"{machine}.MoveToUserStack({source!.Register});"],
            Operation.MoveFromUserStack => [$"{machine}.MoveFromUserStack({destination!.Register});"],
            _ => throw new RecompilerGap(instruction, "the runtime has no operation for it")
        };
    }

    private IEnumerable<string> CheckBounds(Instruction instruction, IControlTransfer transfer)
    {
        var source = instruction.Source!;
        var statements = new List<string> { $"var bound = {Location(source, OperandSize.Word)};" };
        var condition = $"if ({machine}.OutsideBounds(bound, {instruction.Destination!.Register}))";
        if (source.IsMemory)
        {
            var faultReturn = source.Mode switch
            {
                AddressingMode.PreDecrement => instruction.Address + 4,
                AddressingMode.AbsoluteShort or AddressingMode.AbsoluteLong => instruction.Next,
                _ => instruction.Address + 2
            };
            var programSpace = source.Mode is AddressingMode.ProgramDisplacement or AddressingMode.ProgramIndexed;
            var handler = $"{machine}.ReadAddressError(bound.Address, 0x{instruction.Data:X4}, 0x{faultReturn:X}, {Boolean(programSpace)})";
            statements.Add("if ((bound.Address & 1) != 0)");
            statements.Add("{");
            statements.AddRange(transfer.HandleException(handler, instruction.Next).Select(Indent));
            statements.Add("}");
            condition = $"else {condition}";
        }

        statements.Add(condition);
        statements.Add("{");
        statements.AddRange(transfer.HandleException($"{machine}.EnterException(6, 0x{instruction.Next:X})", instruction.Next).Select(Indent));
        statements.Add("}");
        return statements;
    }

    private string? PortName(uint address) => address switch
    {
        0xA04000 => "SoundPorts.FmAddress",
        0xA04001 => "SoundPorts.FmData",
        0xA04002 => "SoundPorts.FmSecondAddress",
        0xA04003 => "SoundPorts.FmSecondData",
        _ => videoPorts.Name(address)
    };

    private string? SoundWrite(Instruction instruction, AddressRegisterValues registers)
    {
        if (instruction.Size != OperandSize.Byte || instruction.Destination is not { } destination)
        {
            return null;
        }

        var address = destination.Mode switch
        {
            AddressingMode.AbsoluteLong => destination.Value,
            AddressingMode.Indirect => registers.Value(destination.Register),
            _ => null
        };
        var call = address switch
        {
            0xA04000 => "SelectFmRegister(0, ",
            0xA04001 => "SetFmRegister(0, ",
            0xA04002 => "SelectFmRegister(1, ",
            0xA04003 => "SetFmRegister(1, ",
            0xC00011 when destination.Mode == AddressingMode.Indirect || instruction.Source!.Mode == AddressingMode.Immediate => "WritePsg(",
            _ => null
        };
        if (call is null)
        {
            return null;
        }

        var port = destination.Mode switch
        {
            AddressingMode.Indirect => $", {Location(destination, instruction.Size)}",
            _ => ""
        };
        return $"{machine}.{call}{PortSource(instruction)}{port});";
    }

    private string? VideoCommand(Instruction instruction, AddressRegisterValues registers)
    {
        if (instruction.Source is not { Mode: AddressingMode.Immediate } immediate || instruction.Destination is not { } destination)
        {
            return null;
        }

        var port = destination switch
        {
            { Mode: AddressingMode.AbsoluteLong or AddressingMode.AbsoluteShort, Value: 0xC00004 } => "",
            { Mode: AddressingMode.AbsoluteLong or AddressingMode.AbsoluteShort } when videoCommands.IsControlPort(destination.Value) => $", {Location(destination, instruction.Size)}",
            { Mode: AddressingMode.Indirect } when registers.Value(destination.Register) is { } held && videoCommands.IsControlPort(held) => $", {Location(destination, instruction.Size)}",
            _ => null
        };
        if (port is null)
        {
            return null;
        }

        var call = instruction.Size switch
        {
            OperandSize.Word => videoCommands.RegisterWrite(immediate.Value),
            OperandSize.Long => videoCommands.AddressCommand(immediate.Value),
            _ => null
        };
        if (call is null)
        {
            return null;
        }

        return $"{machine}.{call}{port});";
    }

    private string? VideoData(Instruction instruction, AddressRegisterValues registers)
    {
        if (instruction.Size is not (OperandSize.Word or OperandSize.Long) || instruction.Destination is not { } destination)
        {
            return null;
        }

        var port = destination switch
        {
            { Mode: AddressingMode.AbsoluteLong or AddressingMode.AbsoluteShort } when (destination.Value & 0xFFFFFF) == DataPort => "",
            { Mode: AddressingMode.Indirect } when registers.Value(destination.Register) is DataPort => $", {Location(destination, instruction.Size)}",
            _ => null
        };
        if (port is null)
        {
            return null;
        }

        return $"{machine}.WriteVideoData({Size(instruction.Size)}, {PortSource(instruction)}{port});";
    }

    private string PortSource(Instruction instruction)
    {
        var source = instruction.Source!;
        if (source.Mode == AddressingMode.PostIncrement)
        {
            return MachineLocation(source, instruction.Size);
        }

        return Location(source, instruction.Size);
    }

    private string Arithmetic(string verb, Instruction instruction)
    {
        if (instruction.Destination is { Mode: AddressingMode.AddressRegister } address)
        {
            return $"{machine}.{verb}Address({Size(instruction.Size)}, {Location(instruction.Source!, instruction.Size)}, {address.Register});";
        }

        return Binary(verb, instruction);
    }

    private string Binary(string verb, Instruction instruction)
    {
        return $"{machine}.{verb}({Size(instruction.Size)}, {Location(instruction.Source!, instruction.Size)}, {Location(instruction.Destination!, instruction.Size)});";
    }

    private string Unary(string verb, Instruction instruction)
    {
        return $"{machine}.{verb}({Size(instruction.Size)}, {Location(instruction.Destination!, instruction.Size)});";
    }

    private string Shift(Instruction instruction)
    {
        var (kind, left) = instruction.Operation switch
        {
            Operation.ArithmeticShiftLeft => ("Arithmetic", "true"),
            Operation.ArithmeticShiftRight => ("Arithmetic", "false"),
            Operation.LogicalShiftLeft => ("Logical", "true"),
            Operation.LogicalShiftRight => ("Logical", "false"),
            Operation.RotateLeft => ("Rotate", "true"),
            Operation.RotateRight => ("Rotate", "false"),
            Operation.RotateExtendLeft => ("RotateExtend", "true"),
            _ => ("RotateExtend", "false")
        };
        var count = instruction.Source switch
        {
            null => "1",
            { Mode: AddressingMode.Immediate } immediate => immediate.Value.ToString(),
            { } register => $"{machine}.ShiftCount({register.Register})"
        };
        return $"{machine}.Shift(RecompiledShift.{kind}, {left}, {Size(instruction.Size)}, {count}, {Location(instruction.Destination!, instruction.Size)});";
    }

    private string BitOperation(string verb, Instruction instruction)
    {
        var number = instruction.Source! switch
        {
            { Mode: AddressingMode.Immediate } immediate => $"0x{immediate.Value:X}",
            { } register => $"{machine}.DataRegisters[{register.Register}]"
        };
        return $"{machine}.Bit(RecompiledBitOperation.{verb}, {number}, {Location(instruction.Destination!, instruction.Size)});";
    }

    private string MoveMultiple(Instruction instruction)
    {
        var size = Size(instruction.Size);
        var mask = instruction.Data;
        if (instruction.Destination is { Mode: AddressingMode.PreDecrement } decremented)
        {
            return $"{machine}.MoveMultipleToPreDecrement({size}, 0x{Reverse(mask):X}, {decremented.Register});";
        }

        if (instruction.Destination is { } memory)
        {
            return $"{machine}.MoveMultipleToMemory({size}, 0x{mask:X}, {Location(memory, instruction.Size)});";
        }

        if (instruction.Source is { Mode: AddressingMode.PostIncrement } incremented)
        {
            return $"{machine}.MoveMultipleFromPostIncrement({size}, 0x{mask:X}, {incremented.Register});";
        }

        return $"{machine}.MoveMultipleFromMemory({size}, 0x{mask:X}, {Location(instruction.Source!, instruction.Size)});";
    }

    private int Reverse(int mask)
    {
        var reversed = 0;
        for (var bit = 0; bit < 16; bit++)
        {
            if ((mask & (1 << bit)) != 0)
            {
                reversed |= 1 << (15 - bit);
            }
        }

        return reversed;
    }

    private int RegisterIndex(Operand operand)
    {
        if (operand.Mode == AddressingMode.AddressRegister)
        {
            return operand.Register + 8;
        }

        return operand.Register;
    }

    private string Location(Operand operand, OperandSize size)
    {
        if (locations is not null && locations.TryGetValue(operand, out var location))
        {
            return location;
        }

        return MachineLocation(operand, size);
    }

    private string MachineLocation(Operand operand, OperandSize size)
    {
        return operand.Mode switch
        {
            AddressingMode.DataRegister => $"{machine}.Data({operand.Register})",
            AddressingMode.AddressRegister => $"{machine}.Address({operand.Register})",
            AddressingMode.Indirect => $"{machine}.Indirect({operand.Register})",
            AddressingMode.PostIncrement => $"{machine}.PostIncrement({operand.Register}, {Size(size)})",
            AddressingMode.PreDecrement => $"{machine}.PreDecrement({operand.Register}, {Size(size)})",
            AddressingMode.Displacement => $"{machine}.Displacement({operand.Register}, {operand.Displacement})",
            AddressingMode.Indexed => $"{machine}.Indexed({operand.Register}, {operand.Displacement}, {operand.IndexRegister}, {Boolean(operand.LongIndex)})",
            AddressingMode.AbsoluteShort or AddressingMode.AbsoluteLong => $"{machine}.Absolute({PortName(operand.Value) ?? $"0x{operand.Value:X}"})",
            AddressingMode.ProgramDisplacement => $"{machine}.Absolute(0x{operand.Value & 0xFFFFFF:X})",
            AddressingMode.ProgramIndexed => $"{machine}.ProgramIndexed(0x{operand.Value & 0xFFFFFF:X}, {operand.IndexRegister}, {Boolean(operand.LongIndex)})",
            _ => $"{machine}.Immediate(0x{Masked(operand.Value, size):X})"
        };
    }

    private uint Masked(uint value, OperandSize size)
    {
        return size switch
        {
            OperandSize.Byte => value & 0xFF,
            OperandSize.Word => value & 0xFFFF,
            _ => value
        };
    }

    private string Boolean(bool value)
    {
        if (value)
        {
            return "true";
        }

        return "false";
    }

    private string Size(OperandSize size)
    {
        return size switch
        {
            OperandSize.Byte => "RecompiledSize.Byte",
            OperandSize.Word => "RecompiledSize.Word",
            OperandSize.Long => "RecompiledSize.Long",
            _ => throw new InvalidOperationException("An operand size is needed here")
        };
    }

    private string Indent(string statement)
    {
        return "    " + statement;
    }
}
