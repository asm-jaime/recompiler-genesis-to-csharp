using GenesisRecompiler.Decoding;

namespace GenesisRecompiler.Discovery;

internal sealed class TableFlow
{
    private readonly RegisterTracking tracking = new();
    private readonly StaticOperands operands = new();
    private readonly Dictionary<uint, TableAddress> accessors = [];

    public TableFlow(RoutineMap map)
    {
        foreach (var routine in map.Routines)
        {
            if (ReturnedTable(routine.Instructions) is { } table)
            {
                accessors.Add(routine.Entry, table);
            }
        }
    }

    public IReadOnlyDictionary<uint, TableAddress> Accessors => accessors;

    private TableAddress? ReturnedTable(IReadOnlyList<Instruction> instructions)
    {
        if (instructions.Count is < 3 or > 32 || instructions[^1].Operation != Operation.Return)
        {
            return null;
        }

        var registers = new TableRegisters();
        foreach (var instruction in instructions.Take(instructions.Count - 1))
        {
            if (tracking.EndsAt(instruction))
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

    public void Visit(Routine routine, Action<uint, TableRegisters>? beforeJoin = null,
        Action<Instruction, Operand, TableAddress>? onAccess = null)
    {
        var joins = tracking.JumpEntries(routine);
        joins.UnionWith(routine.Instructions.Where(instruction => instruction.Operation is Operation.Branch or Operation.DecrementAndBranch)
            .Select(instruction => instruction.Target & RomImage.AddressMask));

        var registers = new TableRegisters();
        var next = routine.Entry;
        foreach (var instruction in routine.Instructions)
        {
            if (instruction.Address == next)
            {
                beforeJoin?.Invoke(next, registers);
            }

            if (instruction.Address != next || joins.Contains(instruction.Address))
            {
                registers.Reset();
            }

            next = instruction.Next;
            if (tracking.EndsAt(instruction))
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
                if (onAccess is not null && operand is { IsMemory: true } && instruction.Size != OperandSize.None &&
                    instruction.Operation is not (Operation.LoadEffectiveAddress or Operation.PushEffectiveAddress or Operation.MovePeripheral) &&
                    registers.Location(operand) is { Stride: > 0 } table)
                {
                    onAccess(instruction, operand, table);
                }
            }

            Observe(instruction.Source);
            Observe(instruction.Destination);
            registers.Update(instruction);
        }
    }
}
