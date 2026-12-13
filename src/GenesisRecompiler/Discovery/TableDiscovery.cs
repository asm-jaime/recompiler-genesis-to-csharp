using GenesisRecompiler.Decoding;

namespace GenesisRecompiler.Discovery;

public sealed class TableDiscovery
{
    private readonly StaticOperands operands = new();

    public IEnumerable<DataGroup> Discover(RoutineMap map)
    {
        var accessors = new Dictionary<uint, Table>();
        foreach (var routine in map.Routines)
        {
            if (ReturnedTable(routine.Instructions) is { } table && (table.Address >= RomImage.WorkRamStart ||
                table.Address >= RomImage.CodeStart && table.Address + table.Stride <= map.RomLength))
            {
                accessors.Add(routine.Entry, table);
            }
        }

        if (accessors.Count == 0)
        {
            yield break;
        }

        var uses = new List<TableUse>();
        foreach (var routine in map.Routines.Where(routine => routine.Calls.Any(accessors.ContainsKey)))
        {
            Collect(routine, accessors, uses);
        }

        foreach (var group in accessors.GroupBy(pair => pair.Value.Address).OrderBy(group => group.Key))
        {
            var table = group.First().Value;
            if (group.Any(pair => pair.Value != table))
            {
                continue;
            }

            var fields = Fields(table, uses.Where(use => use.Table == table));
            if (fields.Count > 0)
            {
                yield return new DataGroup(table.Address, table.Stride, fields) { Accessors = group.Select(pair => pair.Key).ToList() };
            }
        }
    }

    private Table? ReturnedTable(IReadOnlyList<Instruction> instructions)
    {
        if (instructions.Count is < 3 or > 32 || instructions[^1].Operation != Operation.Return ||
            instructions.Take(instructions.Count - 1).Any(Boundary))
        {
            return null;
        }

        if (instructions[^2] is { Operation: Operation.AddImmediate or Operation.Add, Size: OperandSize.Long,
            Source: { Mode: AddressingMode.Immediate } basis, Destination: { Mode: AddressingMode.DataRegister, Register: 0 } }
            && Scale(instructions[^3]) is int stride)
        {
            return new Table(basis.Value & RomImage.AddressMask, stride);
        }

        if (instructions.Count < 5 || instructions[^2] is not { Operation: Operation.Move, Size: OperandSize.Long,
            Source: { Mode: AddressingMode.AddressRegister } result, Destination: { Mode: AddressingMode.DataRegister, Register: 0 } }
            || instructions[^3] is not { Operation: Operation.AddAddress, Size: OperandSize.Long, Source: { Mode: AddressingMode.DataRegister, Register: 0 } } addition
            || addition.Destination != result || Scale(instructions[^4]) is not int step)
        {
            return null;
        }

        var registers = new AddressRegisterValues();
        foreach (var instruction in instructions.Take(instructions.Count - 4))
        {
            uint? address = instruction switch
            {
                { Operation: Operation.MoveAddress, Size: OperandSize.Long, Source.Mode: AddressingMode.Immediate } => instruction.Source.Value,
                { Operation: Operation.LoadEffectiveAddress } => operands.Address(instruction.Source),
                _ => null
            };
            registers.Update(instruction, address);
        }

        if (registers.Value(result.Register) is uint pointer)
        {
            return new Table(pointer & RomImage.AddressMask, step);
        }

        return null;
    }

    private int? Scale(Instruction instruction)
    {
        if (instruction is not { Destination: { Mode: AddressingMode.DataRegister, Register: 0 }, Source: { Mode: AddressingMode.Immediate } source })
        {
            return null;
        }

        return instruction.Operation switch
        {
            Operation.MultiplySigned or Operation.MultiplyUnsigned when source.Value is > 0 and <= 4096 => (int)source.Value,
            Operation.LogicalShiftLeft or Operation.ArithmeticShiftLeft when instruction.Size == OperandSize.Long => 1 << (int)source.Value,
            _ => null
        };
    }

    private bool Boundary(Instruction instruction) => instruction.Operation is Operation.Branch or Operation.DecrementAndBranch
        or Operation.Jump or Operation.JumpToSubroutine or Operation.BranchToSubroutine or Operation.Return or Operation.ReturnAndRestore
        or Operation.ReturnFromException or Operation.Trap or Operation.TrapOnOverflow or Operation.Check or Operation.Stop
        or Operation.Illegal or Operation.LineA or Operation.LineF;

    private void Collect(Routine routine, Dictionary<uint, Table> accessors, List<TableUse> uses)
    {
        var joins = routine.Instructions.Where(instruction => instruction.Operation is Operation.Branch or Operation.DecrementAndBranch)
            .Select(instruction => instruction.Target & RomImage.AddressMask).Concat(routine.JumpTargets).Append(routine.Entry).ToHashSet();
        foreach (var jump in routine.Instructions.Where(instruction => instruction.Operation == Operation.Jump))
        {
            if (operands.Address(jump.Source) is uint target)
            {
                joins.Add(target);
            }
        }

        var registers = new Table?[8];
        Table? returned = null;
        var next = routine.Entry;
        foreach (var instruction in routine.Instructions)
        {
            if (instruction.Address != next || joins.Contains(instruction.Address))
            {
                returned = null;
                Array.Clear(registers);
            }

            next = instruction.Next;
            if (Boundary(instruction) || instruction.Operation is Operation.Exchange or Operation.Link or Operation.Unlink or Operation.MoveMultiple)
            {
                uint? target = instruction.Operation switch
                {
                    Operation.BranchToSubroutine => instruction.Target & RomImage.AddressMask,
                    Operation.JumpToSubroutine => operands.Address(instruction.Source),
                    _ => null
                };
                returned = accessors.GetValueOrDefault(target ?? 0);
                Array.Clear(registers);
                continue;
            }

            void Observe(Operand? operand)
            {
                if (operand is { Mode: AddressingMode.PostIncrement or AddressingMode.PreDecrement })
                {
                    registers[operand.Register] = null;
                }

                if (operand is { Mode: AddressingMode.Indirect or AddressingMode.Displacement, Register: < 7, Displacement: >= 0 }
                    && registers[operand.Register] is { } table && instruction.Size != OperandSize.None
                    && instruction.Operation is not (Operation.LoadEffectiveAddress or Operation.PushEffectiveAddress or Operation.MovePeripheral))
                {
                    uses.Add(new TableUse(table, instruction.Size, new DataAccess(routine.Entry, instruction, operand)));
                }
            }

            Observe(instruction.Source);
            Observe(instruction.Destination);
            if (instruction.Destination is { Mode: AddressingMode.AddressRegister } destination)
            {
                registers[destination.Register] = instruction switch
                {
                    { Operation: Operation.MoveAddress, Size: OperandSize.Long, Source: { Mode: AddressingMode.DataRegister, Register: 0 } } => returned,
                    { Operation: Operation.MoveAddress, Size: OperandSize.Long, Source.Mode: AddressingMode.AddressRegister } => registers[instruction.Source.Register],
                    _ => null
                };
            }

            if (instruction.Destination is { Mode: AddressingMode.DataRegister, Register: 0 })
            {
                returned = null;
            }
        }
    }

    private List<DataField> Fields(Table table, IEnumerable<TableUse> uses)
    {
        var candidates = uses.GroupBy(use => (use.Access.Operand.Displacement, use.Size))
            .Select(group => new DataField(group.Key.Displacement, group.Key.Size, group.Select(use => use.Access).ToList()))
            .OrderBy(field => field.Offset).ToList();
        var claims = new int[table.Stride];
        foreach (var field in candidates)
        {
            for (var index = field.Offset; index < field.Offset + field.Width && index < table.Stride; index++)
            {
                claims[index]++;
            }
        }

        return candidates.Where(field => field.Offset + field.Width <= table.Stride &&
            Enumerable.Range(field.Offset, field.Width).All(index => claims[index] == 1) &&
            (table.Address >= RomImage.WorkRamStart || field.Accesses.All(access => access.Written is false))).ToList();
    }

    private sealed record Table(uint Address, int Stride);

    private sealed record TableUse(Table Table, OperandSize Size, DataAccess Access);
}
