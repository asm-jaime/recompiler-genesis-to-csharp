using GenesisRecompiler.Decoding;

namespace GenesisRecompiler.Discovery;

internal sealed record LoopStep(Instruction Instruction, bool Conditional);

internal sealed record CountedLoop(Instruction Test, IReadOnlyList<LoopStep> Body)
{
    public int? Iterations(TableRegisters registers)
    {
        var initial = registers.Counter(Test.Destination!.Register, Test.Size);
        if (Test.Operation == Operation.DecrementAndBranch)
        {
            return initial + 1;
        }

        if (initial == 0 && Test.Source!.Value <= 65536)
        {
            return (int)Test.Source.Value;
        }

        return null;
    }
}

internal sealed class CountedLoops
{
    private readonly RegisterTracking tracking = new();

    public Dictionary<uint, CountedLoop> Find(Routine routine)
    {
        var loops = new Dictionary<uint, CountedLoop>();
        var instructions = routine.Instructions;
        var branches = instructions.Where(instruction => instruction.Operation is Operation.Branch or Operation.DecrementAndBranch)
            .ToLookup(instruction => instruction.Target & RomImage.AddressMask);
        var entries = tracking.JumpEntries(routine);

        for (var start = 1; start < instructions.Count; start++)
        {
            var header = instructions[start].Address;
            var incoming = branches[header];
            if (incoming.Count() != 1 || incoming.First().Address <= header)
            {
                continue;
            }

            var back = incoming.First();
            var end = start;
            while (instructions[end].Address < back.Address)
            {
                end++;
            }

            var test = CounterTest(back, instructions[end - 1]);
            var previous = instructions[start - 1];
            if (test is null || previous.Next != header)
            {
                continue;
            }

            var setup = header;
            if (previous is { Operation: Operation.Branch, Condition: Condition.True })
            {
                if (previous.Target != test.Address || test == back || entries.Contains(previous.Address) || branches.Contains(previous.Address))
                {
                    continue;
                }

                setup = previous.Address;
            }

            var region = instructions.Skip(start).Take(end - start + 1).ToList();
            if (region.Any(instruction => entries.Contains(instruction.Address) ||
                branches[instruction.Address].Any(branch => branch.Address < setup || branch.Address > back.Address)))
            {
                continue;
            }

            if (Body(region, test) is { } body)
            {
                loops.Add(setup, new CountedLoop(test, body));
            }
        }

        return loops;
    }

    private Instruction? CounterTest(Instruction back, Instruction comparison)
    {
        if (back is { Operation: Operation.DecrementAndBranch, Condition: Condition.False })
        {
            return back;
        }

        if (back is { Operation: Operation.Branch, Condition: Condition.CarrySet } &&
            comparison is { Operation: Operation.CompareImmediate or Operation.Compare, Source.Mode: AddressingMode.Immediate,
                Destination.Mode: AddressingMode.DataRegister } && comparison.Next == back.Address)
        {
            return comparison;
        }

        return null;
    }

    private List<LoopStep>? Body(List<Instruction> region, Instruction test)
    {
        var body = new List<LoopStep>();
        var next = region[0].Address;
        var conditionalUntil = 0u;
        var increments = 0;
        foreach (var instruction in region)
        {
            if (instruction.Address != next)
            {
                return null;
            }

            if (instruction == test)
            {
                break;
            }

            next = instruction.Next;
            if (instruction.Operation == Operation.Branch)
            {
                if (instruction.Condition == Condition.True || instruction.Target <= instruction.Address || instruction.Target > test.Address)
                {
                    return null;
                }

                conditionalUntil = Math.Max(conditionalUntil, instruction.Target);
                continue;
            }

            if (tracking.EndsAt(instruction) || instruction.Operation == Operation.MovePeripheral)
            {
                return null;
            }

            var conditional = instruction.Address < conditionalUntil;
            if (instruction.Destination == test.Destination && instruction.Operation is not (Operation.Compare or Operation.CompareImmediate or Operation.Test or Operation.BitTest))
            {
                if (conditional || instruction.Size != test.Size ||
                    instruction is not { Operation: Operation.AddQuick or Operation.AddImmediate or Operation.Add, Source: { Mode: AddressingMode.Immediate, Value: 1 } })
                {
                    return null;
                }

                increments++;
            }

            body.Add(new LoopStep(instruction, conditional));
        }

        var expected = test.Operation switch
        {
            Operation.DecrementAndBranch => 0,
            _ => 1
        };
        if (increments != expected)
        {
            return null;
        }

        return body;
    }
}
