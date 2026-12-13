using GenesisRecompiler.Decoding;

namespace GenesisRecompiler.Discovery;

public sealed record DataAccess(uint Entry, uint Site, Operand Operand, bool Read, bool Written)
{
    public DataAccess(uint entry, Instruction instruction, Operand operand)
        : this(entry, instruction.Address, operand,
            ReferenceEquals(operand, instruction.Source) || instruction.Operation is not (Operation.Move or Operation.MoveFromStatus or Operation.SetConditional or Operation.Clear),
            ReferenceEquals(operand, instruction.Destination) && instruction.Operation is not (Operation.Compare or Operation.CompareImmediate or Operation.CompareMemory or Operation.Test or Operation.BitTest))
    {
    }
}

public sealed record DataField(int Offset, OperandSize Size, IReadOnlyList<DataAccess> Accesses)
{
    public int ElementCount { get; init; } = 1;

    public int Width => ElementCount * (Size switch
    {
        OperandSize.Byte => 1,
        OperandSize.Word => 2,
        OperandSize.Long => 4,
        _ => throw new InvalidOperationException("A data field needs a size")
    });
}

public sealed record DataGroup(uint Address, int Stride, IReadOnlyList<DataField> Fields)
{
    internal bool FromLoop { get; init; }

    public IReadOnlyList<uint> Accessors { get; init; } = [];

    public bool ReadOnly => (Address & RomImage.AddressMask) < RomImage.WorkRamStart;

    public IEnumerable<DataAccess> Accesses => Fields.SelectMany(member => member.Accesses);
}

public sealed class DataMap(IReadOnlyList<DataGroup> groups)
{
    public IReadOnlyList<DataGroup> Groups => groups;

    public IReadOnlyDictionary<uint, DataGroup[]> GroupsByRoutine { get; } = groups
        .SelectMany(group => group.Accessors.Concat(group.Accesses.Select(access => access.Entry)).Distinct()
            .Select(entry => (Entry: entry, Group: group)))
        .GroupBy(link => link.Entry)
        .ToDictionary(links => links.Key, links => links.Select(link => link.Group).ToArray());
}
