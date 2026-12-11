using GenesisRecompiler.Decoding;

namespace GenesisRecompiler.Discovery;

public sealed class JumpTableReader(RomImage rom, InstructionDecoder decoder, CodeClaims claims, StaticOperands staticOperands, CodeProbe probe)
{
    private const int MaximumCases = 1024;
    private const int BoundSearchLength = 16;

    private readonly Dictionary<uint, IReadOnlyList<uint>> tablesRead = [];

    public IReadOnlyList<uint>? Resolve(Instruction jump, IReadOnlyList<Instruction> before, AddressRegisterValues registers)
    {
        if (jump.Source is { Mode: AddressingMode.Indirect or AddressingMode.Displacement } && LastWriter(before, new Operand(AddressingMode.AddressRegister, jump.Source.Register)) < 0)
        {
            var known = registers.Value(jump.Source.Register);
            if (known is null)
            {
                return null;
            }

            return [(uint)(known.Value + jump.Source.Displacement) & RomImage.AddressMask];
        }

        var operand = jump.Source;
        if (operand is null)
        {
            return null;
        }

        return operand.Mode switch
        {
            AddressingMode.Indirect => ThroughAddressRegister(operand, before),
            AddressingMode.Displacement => DisplacedFromKnownBase(operand, before),
            AddressingMode.ProgramIndexed => IndexedTable(operand.Value, operand, before, null),
            AddressingMode.Indexed => IndexedFromKnownBase(operand, before),
            _ => null
        };
    }

    private IReadOnlyList<uint>? ThroughAddressRegister(Operand operand, IReadOnlyList<Instruction> before)
    {
        var position = LastWriter(before, new Operand(AddressingMode.AddressRegister, operand.Register));
        if (position < 0)
        {
            return null;
        }

        var writer = before[position];
        var loaded = KnownAddress(writer);
        if (loaded is not null)
        {
            return [loaded.Value];
        }

        if (writer.Operation is not (Operation.MoveAddress or Operation.Move) || writer.Size != OperandSize.Long || writer.Source is null)
        {
            return null;
        }

        return writer.Source.Mode switch
        {
            AddressingMode.ProgramIndexed => LongTable(writer.Source.Value),
            AddressingMode.Indexed => LongTableFromKnownBase(writer.Source, before.Take(position).ToList()),
            _ => null
        };
    }

    private IReadOnlyList<uint>? LongTableFromKnownBase(Operand source, IReadOnlyList<Instruction> before)
    {
        var tableBase = KnownRegisterAddress(before, source.Register);
        if (tableBase is null)
        {
            return null;
        }

        return LongTable((uint)(tableBase.Value + source.Displacement) & RomImage.AddressMask);
    }

    private IReadOnlyList<uint>? DisplacedFromKnownBase(Operand operand, IReadOnlyList<Instruction> before)
    {
        var registerBase = KnownRegisterAddress(before, operand.Register);
        if (registerBase is null)
        {
            return null;
        }

        return [(uint)(registerBase.Value + operand.Displacement) & RomImage.AddressMask];
    }

    private IReadOnlyList<uint>? IndexedFromKnownBase(Operand operand, IReadOnlyList<Instruction> before)
    {
        var registerBase = KnownRegisterAddress(before, operand.Register);
        if (registerBase is null)
        {
            return null;
        }

        return IndexedTable((uint)(registerBase.Value + operand.Displacement) & RomImage.AddressMask, operand, before, operand.Register);
    }

    private IReadOnlyList<uint>? IndexedTable(uint tableBase, Operand operand, IReadOnlyList<Instruction> before, int? baseRegister)
    {
        var position = LastWriter(before, IndexRegister(operand));
        var index = WriterAt(before, position);
        if (index is { Operation: Operation.Move, Size: OperandSize.Word, Source: not null } && LoadsFromSameTable(index.Source, operand, baseRegister))
        {
            return WordOffsetTable(tableBase, CaseCount(before, IndexRegister(operand)));
        }

        return BranchTable(tableBase);
    }

    private bool LoadsFromSameTable(Operand source, Operand jump, int? baseRegister)
    {
        return baseRegister switch
        {
            null => source.Mode == AddressingMode.ProgramIndexed && source.Value == jump.Value,
            _ => source.Mode == AddressingMode.Indexed && source.Register == baseRegister && source.Displacement == jump.Displacement
        };
    }

    private IReadOnlyList<uint>? BranchTable(uint tableBase)
    {
        var cases = new List<uint>();
        var end = rom.Length;
        var address = tableBase;
        while (address < end && cases.Count < MaximumCases && rom.IsCodeAddress(address))
        {
            if (claims.IsInstructionStart(address) is false && claims.IsFree(address, 2) is false)
            {
                break;
            }

            var instruction = decoder.Decode(rom, address);
            var target = CaseTarget(instruction);
            if (target is null || rom.IsCodeAddress(target.Value) is false)
            {
                break;
            }

            cases.Add(address);
            if (target.Value > tableBase && target.Value < end)
            {
                end = target.Value;
            }

            address = instruction.Next;
        }

        return NonEmpty(cases);
    }

    private uint? CaseTarget(Instruction instruction)
    {
        return instruction switch
        {
            { Operation: Operation.Branch, Condition: Condition.True } => instruction.Target & RomImage.AddressMask,
            { Operation: Operation.Jump } => staticOperands.Address(instruction.Source),
            _ => null
        };
    }

    private int? CaseCount(IReadOnlyList<Instruction> before, Operand index)
    {
        var related = new HashSet<Operand> { index };
        var first = Math.Max(0, before.Count - BoundSearchLength);
        for (var position = before.Count - 2; position >= first; position--)
        {
            var instruction = before[position];
            if (instruction.Destination is { } destination && related.Contains(destination))
            {
                var bound = BoundOf(instruction, before[position + 1]);
                if (bound is not null)
                {
                    return bound;
                }

                if (instruction is { Operation: Operation.MoveQuick or Operation.Clear })
                {
                    related.Remove(destination);
                }

                if (instruction is { Operation: Operation.Move, Source.Mode: AddressingMode.DataRegister })
                {
                    related.Add(instruction.Source);
                }
            }
        }

        return null;
    }

    private int? BoundOf(Instruction compare, Instruction branch)
    {
        if (compare is not { Operation: Operation.Compare or Operation.CompareImmediate, Source: { Mode: AddressingMode.Immediate } limit })
        {
            return null;
        }

        return branch switch
        {
            { Operation: Operation.Branch, Condition: Condition.Higher } => (int)limit.Value + 1,
            { Operation: Operation.Branch, Condition: Condition.CarryClear } => (int)limit.Value,
            _ => null
        };
    }

    private IReadOnlyList<uint>? WordOffsetTable(uint tableBase, int? caseCount)
    {
        if (tablesRead.TryGetValue(tableBase, out var known))
        {
            return known;
        }

        var targets = new List<uint>();
        var end = rom.Length;
        var address = tableBase;
        while (address + 2 <= end && targets.Count < (caseCount ?? MaximumCases) && claims.IsFree(address, 2))
        {
            var target = (uint)(tableBase + (short)rom.ReadWord(address)) & RomImage.AddressMask;
            var insideTable = target >= tableBase && target < address + 2;
            if (rom.IsCodeAddress(target) is false || insideTable)
            {
                break;
            }

            targets.Add(target);
            if (caseCount is null && target > tableBase && target < end)
            {
                end = target;
            }

            address += 2;
        }

        claims.ClaimData(tableBase, address - tableBase);
        return Remember(tableBase, targets);
    }

    private IReadOnlyList<uint>? LongTable(uint tableBase)
    {
        if (tablesRead.TryGetValue(tableBase, out var known))
        {
            return known;
        }

        var targets = new List<uint>();
        var end = rom.Length;
        var address = tableBase;
        while (address + 4 <= end && targets.Count < MaximumCases && claims.IsFree(address, 4))
        {
            var target = rom.ReadLong(address);
            if (target > RomImage.AddressMask || rom.IsCodeAddress(target) is false || IsCode(target) is false)
            {
                break;
            }

            targets.Add(target);
            if (target > tableBase && target < end)
            {
                end = target;
            }

            address += 4;
        }

        claims.ClaimData(tableBase, address - tableBase);
        return Remember(tableBase, targets);
    }

    private bool IsCode(uint target)
    {
        return claims.IsInstructionStart(target) || probe.LooksLikeCode(target);
    }

    private IReadOnlyList<uint>? Remember(uint tableBase, List<uint> targets)
    {
        if (targets.Count > 0)
        {
            tablesRead[tableBase] = targets;
        }

        return NonEmpty(targets);
    }

    private IReadOnlyList<uint>? NonEmpty(List<uint> targets)
    {
        if (targets.Count == 0)
        {
            return null;
        }

        return targets;
    }

    private uint? KnownRegisterAddress(IReadOnlyList<Instruction> before, int addressRegister)
    {
        var writer = WriterAt(before, LastWriter(before, new Operand(AddressingMode.AddressRegister, addressRegister)));
        if (writer is null)
        {
            return null;
        }

        return KnownAddress(writer);
    }

    public uint? KnownAddress(Instruction writer)
    {
        return writer switch
        {
            { Operation: Operation.LoadEffectiveAddress } => staticOperands.Address(writer.Source),
            { Operation: Operation.MoveAddress, Size: OperandSize.Long, Source: { Mode: AddressingMode.Immediate } immediate } => immediate.Value & RomImage.AddressMask,
            _ => null
        };
    }

    private Operand IndexRegister(Operand operand)
    {
        if (operand.IndexRegister < 8)
        {
            return new Operand(AddressingMode.DataRegister, operand.IndexRegister);
        }

        return new Operand(AddressingMode.AddressRegister, operand.IndexRegister - 8);
    }

    private Instruction? WriterAt(IReadOnlyList<Instruction> before, int position)
    {
        if (position < 0)
        {
            return null;
        }

        return before[position];
    }

    private int LastWriter(IReadOnlyList<Instruction> before, Operand register)
    {
        for (var position = before.Count - 1; position >= 0; position--)
        {
            if (before[position].Destination == register)
            {
                return position;
            }
        }

        return -1;
    }
}
