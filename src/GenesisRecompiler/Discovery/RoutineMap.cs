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
    Copied,
}

public enum UnresolvedReason
{
    IndirectTarget,
    TargetOutsideRom,
}

public sealed record UnresolvedJump(uint Address, uint Routine, UnresolvedReason Reason, uint Target = 0);

public sealed record Routine(uint Entry, EntrySource Source, IReadOnlyList<Instruction> Instructions, IReadOnlyList<uint> Calls, IReadOnlyList<uint> JumpTargets);

public sealed record RamCopy(uint RamAddress, uint RomAddress, uint Length);

public sealed class RoutineMap(IReadOnlyList<Routine> routines, IReadOnlyList<UnresolvedJump> unresolvedJumps,
    IReadOnlyList<RamCopy> ramCopies, uint romLength = 0, CodeClaims? claims = null)
{
    private readonly Dictionary<uint, Routine> routinesByEntry = routines.ToDictionary(routine => routine.Entry);

    public uint RomLength => romLength;

    public IReadOnlyList<Routine> Routines => routines;

    public IReadOnlyList<uint> Entries { get; } = routines.Select(routine => routine.Entry).ToList();

    public IReadOnlyList<UnresolvedJump> UnresolvedJumps => unresolvedJumps;

    public IReadOnlyList<RamCopy> RamCopies => ramCopies;

    public bool IsCode(uint address)
    {
        if (claims is not null)
        {
            return claims.IsCode(address);
        }

        return routines.Any(routine => routine.Instructions.Any(instruction => address >= instruction.Address && address < instruction.Next));
    }

    public Routine Routine(uint entry)
    {
        return routinesByEntry[entry];
    }
}
