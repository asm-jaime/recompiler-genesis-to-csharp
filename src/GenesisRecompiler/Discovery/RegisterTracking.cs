using GenesisRecompiler.Decoding;

namespace GenesisRecompiler.Discovery;

internal sealed class RegisterTracking
{
    private readonly StaticOperands operands = new();

    public HashSet<uint> JumpEntries(Routine routine)
    {
        var entries = routine.JumpTargets.Append(routine.Entry).ToHashSet();
        foreach (var jump in routine.Instructions.Where(instruction => instruction.Operation == Operation.Jump))
        {
            if (operands.Address(jump.Source) is uint target)
            {
                entries.Add(target);
            }
        }

        return entries;
    }

    public bool EndsAt(Instruction instruction) => instruction.Operation is Operation.Branch or Operation.DecrementAndBranch
        or Operation.Jump or Operation.JumpToSubroutine or Operation.BranchToSubroutine or Operation.Return or Operation.ReturnAndRestore
        or Operation.ReturnFromException or Operation.Trap or Operation.TrapOnOverflow or Operation.Check or Operation.Stop
        or Operation.Illegal or Operation.LineA or Operation.LineF or Operation.Exchange or Operation.Link or Operation.Unlink or Operation.MoveMultiple;
}
