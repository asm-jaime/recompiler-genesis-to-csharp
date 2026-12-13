using GenesisRecompiler.Decoding;

namespace GenesisRecompiler.Discovery;

internal sealed class PointerLoops(RoutineMap map, Routine routine)
{
    private const int StackRegister = 7;
    private const int MaximumStride = 4096;

    public IEnumerable<TableUse> Uses(CountedLoop loop, TableRegisters registers)
    {
        if (loop.Iterations(registers) is not int count || count < 2)
        {
            yield break;
        }

        for (var register = 0; register < StackRegister; register++)
        {
            if (registers.Pointer(register) is { } pointer)
            {
                foreach (var use in Walk(loop.Body, register, pointer, count))
                {
                    yield return use;
                }
            }
        }
    }

    private IEnumerable<TableUse> Walk(IReadOnlyList<LoopStep> body, int register, TableAddress pointer, int count)
    {
        var fields = new List<DataField>();
        var step = 0;
        foreach (var (instruction, conditional) in body)
        {
            var before = step;
            foreach (var operand in new[] { instruction.Source, instruction.Destination })
            {
                if (operand is null || operand.Register != register)
                {
                    continue;
                }

                if (operand.Mode == AddressingMode.PreDecrement)
                {
                    yield break;
                }

                if (operand.Mode is not (AddressingMode.Indirect or AddressingMode.Displacement or AddressingMode.PostIncrement)
                    || instruction.Operation is Operation.LoadEffectiveAddress or Operation.PushEffectiveAddress)
                {
                    continue;
                }

                var field = new DataField(step + operand.Displacement, instruction.Size, [new DataAccess(routine.Entry, instruction, operand)]);
                fields.Add(field);
                if (operand.Mode == AddressingMode.PostIncrement)
                {
                    step += field.Width;
                }
            }

            if (instruction.Destination is { Mode: AddressingMode.AddressRegister } destination && destination.Register == register &&
                instruction.Operation != Operation.CompareAddress)
            {
                var advance = instruction switch
                {
                    { Operation: Operation.AddAddress or Operation.AddQuick, Source: { Mode: AddressingMode.Immediate, Value: <= MaximumStride } } =>
                        (int)instruction.Source.Value,
                    { Operation: Operation.LoadEffectiveAddress, Source.Mode: AddressingMode.Displacement } when instruction.Source.Register == register =>
                        instruction.Source.Displacement,
                    _ => 0
                };
                if (advance <= 0)
                {
                    yield break;
                }

                step += advance;
            }

            if (step > MaximumStride || step != before && conditional)
            {
                yield break;
            }
        }

        if (step == 0 || fields.Count == 0 || fields.Any(field => field.Offset < 0 || field.Offset + field.Width > step))
        {
            yield break;
        }

        var elements = 1;
        if (pointer.Stride > 0)
        {
            if (step != 1 || count > pointer.Stride)
            {
                yield break;
            }

            elements = count;
        }
        else
        {
            pointer = pointer with { Stride = step };
        }

        var length = step * count;
        if (pointer.Address >= RomImage.WorkRamStart)
        {
            if ((pointer.Address & 0xFFFF) + length > 65536)
            {
                yield break;
            }
        }
        else if (pointer.Address < RomImage.CodeStart || pointer.Address + length > map.RomLength ||
            fields.Any(field => field.Accesses[0].Written) || Enumerable.Range(0, length).Any(offset => map.IsCode(pointer.Address + (uint)offset)))
        {
            yield break;
        }

        foreach (var field in fields)
        {
            yield return new TableUse(pointer, field.Offset, field.Size, field.Accesses[0], elements);
        }
    }
}
