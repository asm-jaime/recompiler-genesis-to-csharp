using GenesisRecompiler.Decoding;

namespace GenesisRecompiler.Discovery;

public enum EntrySource
{
    Reset,
    Vector,
    Call,
    Pointer,
    AfterRoutine,
    Pushed,
}

public enum UnresolvedReason
{
    IndirectTarget,
    TargetOutsideRom,
}

public sealed record UnresolvedJump(uint Address, uint Routine, UnresolvedReason Reason, uint Target = 0);

public sealed record Routine(uint Entry, EntrySource Source, IReadOnlyList<Instruction> Instructions, IReadOnlyList<uint> Calls, IReadOnlyList<uint> JumpTargets);

public sealed class RoutineMap(IReadOnlyList<Routine> routines, IReadOnlyList<UnresolvedJump> unresolvedJumps)
{
    private readonly Dictionary<uint, Routine> routinesByEntry = routines.ToDictionary(routine => routine.Entry);

    public IReadOnlyList<Routine> Routines => routines;

    public IReadOnlyList<uint> Entries { get; } = routines.Select(routine => routine.Entry).ToList();

    public IReadOnlyList<UnresolvedJump> UnresolvedJumps => unresolvedJumps;

    public Routine Routine(uint entry)
    {
        return routinesByEntry[entry];
    }
}
