using GenesisRecompiler.Decoding;

namespace GenesisRecompiler.Discovery;

public sealed class TableDiscovery
{
    private readonly StaticOperands operands = new();

    public IEnumerable<DataGroup> Discover(RoutineMap map)
    {
        var accessors = new Dictionary<uint, TableAddress>();
        foreach (var routine in map.Routines)
        {
            if (ReturnedTable(routine.Instructions) is { } table && InMemory(map, table))
            {
                accessors.Add(routine.Entry, table);
            }
        }

        var uses = new List<TableUse>();
        foreach (var routine in map.Routines)
        {
            Collect(routine, accessors, uses);
        }

        var helpers = accessors.ToLookup(pair => pair.Value.Address);
        foreach (var group in uses.Where(use => InMemory(map, use.Table)).GroupBy(use => use.Table.Address).OrderBy(group => group.Key))
        {
            var table = group.First().Table;
            if (group.Any(use => use.Table != table) || helpers[group.Key].Any(pair => pair.Value != table) ||
                table.Address < RomImage.WorkRamStart && Enumerable.Range(0, table.Stride).Any(offset => map.IsCode(table.Address + (uint)offset)))
            {
                continue;
            }

            var fields = Fields(table, group);
            if (fields.Count > 0)
            {
                yield return new DataGroup(table.Address, table.Stride, fields) { Accessors = helpers[group.Key].Select(pair => pair.Key).ToList() };
            }
        }
    }

    private bool InMemory(RoutineMap map, TableAddress table)
    {
        return table.Address >= RomImage.WorkRamStart ||
            table.Address >= RomImage.CodeStart && table.Address + table.Stride <= map.RomLength;
    }

    private TableAddress? ReturnedTable(IReadOnlyList<Instruction> instructions)
    {
        if (instructions.Count is < 3 or > 32 || instructions[^1].Operation != Operation.Return)
        {
            return null;
        }

        var registers = new TableRegisters();
        foreach (var instruction in instructions.Take(instructions.Count - 1))
        {
            if (Boundary(instruction))
            {
                return null;
            }

            registers.ForgetModifiedAddress(instruction.Source);
            registers.ForgetModifiedAddress(instruction.Destination);
            registers.Update(instruction);
        }

        if (registers.ReturnValue is { Stride: > 0 } result)
        {
            return result;
        }

        return null;
    }

    private bool Boundary(Instruction instruction) => instruction.Operation is Operation.Branch or Operation.DecrementAndBranch
        or Operation.Jump or Operation.JumpToSubroutine or Operation.BranchToSubroutine or Operation.Return or Operation.ReturnAndRestore
        or Operation.ReturnFromException or Operation.Trap or Operation.TrapOnOverflow or Operation.Check or Operation.Stop
        or Operation.Illegal or Operation.LineA or Operation.LineF or Operation.Exchange or Operation.Link or Operation.Unlink or Operation.MoveMultiple;

    private void Collect(Routine routine, Dictionary<uint, TableAddress> accessors, List<TableUse> uses)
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

        var registers = new TableRegisters();
        var next = routine.Entry;
        foreach (var instruction in routine.Instructions)
        {
            if (instruction.Address != next || joins.Contains(instruction.Address))
            {
                registers.Reset();
            }

            next = instruction.Next;
            if (Boundary(instruction))
            {
                uint? target = instruction.Operation switch
                {
                    Operation.BranchToSubroutine => instruction.Target & RomImage.AddressMask,
                    Operation.JumpToSubroutine => operands.Address(instruction.Source),
                    _ => null
                };
                TableAddress? returned = null;
                if (target is uint called && accessors.TryGetValue(called, out var result))
                {
                    returned = result;
                }

                registers.Reset(returned);
                continue;
            }

            void Observe(Operand? operand)
            {
                registers.ForgetModifiedAddress(operand);
                if (operand is not { IsMemory: true } || instruction.Size == OperandSize.None ||
                    instruction.Operation is Operation.LoadEffectiveAddress or Operation.PushEffectiveAddress or Operation.MovePeripheral)
                {
                    return;
                }

                if (registers.Location(operand) is { Stride: > 0 } table)
                {
                    var offset = operand.Displacement;
                    if (operand.Mode == AddressingMode.ProgramIndexed)
                    {
                        offset = 0;
                    }

                    uses.Add(new TableUse(table, offset, instruction.Size, new DataAccess(routine.Entry, instruction, operand)));
                }
            }

            Observe(instruction.Source);
            Observe(instruction.Destination);
            registers.Update(instruction);
        }
    }

    private List<DataField> Fields(TableAddress table, IEnumerable<TableUse> uses)
    {
        var candidates = uses.GroupBy(use => (use.Offset, use.Size))
            .Select(group => new DataField(group.Key.Offset, group.Key.Size, group.Select(use => use.Access).ToList()))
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

    private sealed record TableUse(TableAddress Table, int Offset, OperandSize Size, DataAccess Access);
}
