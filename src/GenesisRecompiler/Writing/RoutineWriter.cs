using System.Text;
using GenesisRecompiler.Decoding;
using GenesisRecompiler.Discovery;

namespace GenesisRecompiler.Writing;

public sealed class RoutineWriter
{
    private const string MethodIndent = "    ";
    private const string StatementIndent = "        ";
    private const int TableRowLength = 12;

    private readonly InstructionWriter instructionWriter = new("machine");

    public string Write(RoutineMap map, string className)
    {
        var entries = map.Entries.ToHashSet();
        var source = new StringBuilder();
        source.Append("using System;\nusing GenesisRecompiler.Runtime;\n\n");
        source.Append($"public sealed class {className}(RecompiledMachine machine) : IRecompiledProgram\n{{\n");
        var resumePoints = map.Routines.ToDictionary(routine => routine.Entry, ResumePoints);
        WriteRun(source);
        source.Append('\n');
        WriteResume(source, map, resumePoints);
        source.Append('\n');
        WriteDispatcher(source, map);
        foreach (var routine in map.Routines)
        {
            source.Append('\n');
            WriteRoutine(source, routine, entries, resumePoints[routine.Entry]);
        }

        source.Append("}\n");
        return source.ToString();
    }

    private SortedSet<uint> ResumePoints(Routine routine)
    {
        var addresses = routine.Instructions.Select(instruction => instruction.Address).ToHashSet();
        var calls = routine.Instructions.Where(instruction => instruction.Operation is Operation.BranchToSubroutine or Operation.JumpToSubroutine);
        var points = new SortedSet<uint>(calls.Select(instruction => instruction.Next).Concat(routine.JumpTargets));
        points.RemoveWhere(point => addresses.Contains(point) is false || point == routine.Entry);
        return points;
    }

    private void WriteRun(StringBuilder source)
    {
        source.Append($"{MethodIndent}public void Run(uint address, uint stopAt)\n{MethodIndent}{{\n");
        source.Append($"{StatementIndent}while ((address & 0xFFFFFF) != stopAt)\n{StatementIndent}{{\n");
        source.Append($"{StatementIndent}    try\n{StatementIndent}    {{\n");
        source.Append($"{StatementIndent}        Resume(address);\n");
        source.Append($"{StatementIndent}        address = machine.ReturnedTo;\n");
        source.Append($"{StatementIndent}    }}\n");
        source.Append($"{StatementIndent}    catch (RecompiledReturnElsewhere elsewhere)\n{StatementIndent}    {{\n");
        source.Append($"{StatementIndent}        address = elsewhere.Address;\n");
        source.Append($"{StatementIndent}    }}\n");
        source.Append($"{StatementIndent}}}\n");
        source.Append($"{MethodIndent}}}\n");
    }

    private void WriteResume(StringBuilder source, RoutineMap map, IReadOnlyDictionary<uint, SortedSet<uint>> resumePoints)
    {
        var owners = new SortedDictionary<uint, uint>();
        foreach (var routine in map.Routines)
        {
            foreach (var point in resumePoints[routine.Entry])
            {
                owners.TryAdd(point, routine.Entry);
            }
        }

        WriteTable(source, "resumePoints", owners.Keys);
        WriteTable(source, "resumeOwners", owners.Values);
        source.Append($"{MethodIndent}public void Resume(uint address)\n{MethodIndent}{{\n");
        source.Append($"{StatementIndent}var index = Array.BinarySearch(resumePoints, address & 0xFFFFFF);\n");
        source.Append($"{StatementIndent}if (index < 0)\n{StatementIndent}{{\n");
        source.Append($"{StatementIndent}    Call(address);\n");
        source.Append($"{StatementIndent}    return;\n");
        source.Append($"{StatementIndent}}}\n\n");
        source.Append($"{StatementIndent}machine.ResumeAt(address & 0xFFFFFF);\n");
        source.Append($"{StatementIndent}Call(resumeOwners[index]);\n");
        source.Append($"{MethodIndent}}}\n");
    }

    private void WriteTable(StringBuilder source, string name, IEnumerable<uint> values)
    {
        source.Append($"{MethodIndent}private readonly uint[] {name} =\n{MethodIndent}[\n");
        foreach (var row in values.Chunk(TableRowLength))
        {
            source.Append($"{StatementIndent}{string.Join(", ", row.Select(value => $"0x{value:X}"))},\n");
        }

        source.Append($"{MethodIndent}];\n\n");
    }

    private void WriteDispatcher(StringBuilder source, RoutineMap map)
    {
        source.Append($"{MethodIndent}public void Call(uint target)\n{MethodIndent}{{\n");
        source.Append($"{StatementIndent}switch (target & 0xFFFFFF)\n{StatementIndent}{{\n");
        foreach (var entry in map.Entries)
        {
            source.Append($"{StatementIndent}    case 0x{entry:X}:\n");
            source.Append($"{StatementIndent}        Routine{entry:X6}();\n");
            source.Append($"{StatementIndent}        return;\n");
        }

        source.Append($"{StatementIndent}}}\n\n");
        source.Append($"{StatementIndent}machine.CallExternal(target);\n");
        source.Append($"{MethodIndent}}}\n");
    }

    private void WriteRoutine(StringBuilder source, Routine routine, IReadOnlySet<uint> entries, SortedSet<uint> resumePoints)
    {
        var addresses = routine.Instructions.Select(instruction => instruction.Address).ToHashSet();
        var labels = new SortedSet<uint>(routine.JumpTargets.Where(addresses.Contains));
        var transfer = new RoutineTransfer(addresses, entries, labels);
        CollectLabels(routine, transfer);
        var body = WriteInstructions(routine, transfer);
        WriteSignature(source, routine, resumePoints);
        for (var index = 0; index < routine.Instructions.Count; index++)
        {
            var address = routine.Instructions[index].Address;
            if (labels.Contains(address))
            {
                source.Append($"{MethodIndent}{transfer.Label(address)}:\n");
            }

            if (resumePoints.Contains(address))
            {
                source.Append($"{MethodIndent}{ResumeLabel(address)}:\n");
            }

            foreach (var statement in body[index])
            {
                if (statement.Length == 0)
                {
                    source.Append('\n');
                    continue;
                }

                source.Append($"{StatementIndent}{statement}\n");
            }
        }

        source.Append($"{MethodIndent}}}\n");
    }

    private void WriteSignature(StringBuilder source, Routine routine, SortedSet<uint> resumePoints)
    {
        source.Append($"{MethodIndent}public void Routine{routine.Entry:X6}()\n{MethodIndent}{{\n");
        if (resumePoints.Count == 0)
        {
            return;
        }

        source.Append($"{StatementIndent}switch (machine.TakeResumeAddress())\n{StatementIndent}{{\n");
        foreach (var point in resumePoints)
        {
            source.Append($"{StatementIndent}    case 0x{point:X}:\n");
            source.Append($"{StatementIndent}        goto {ResumeLabel(point)};\n");
        }

        source.Append($"{StatementIndent}}}\n\n");
    }

    private string ResumeLabel(uint address)
    {
        return $"Resume{address:X6}";
    }

    private void CollectLabels(Routine routine, RoutineTransfer transfer)
    {
        WriteInstructions(routine, transfer);
    }

    private List<List<string>> WriteInstructions(Routine routine, RoutineTransfer transfer)
    {
        var body = new List<List<string>>();
        for (var index = 0; index < routine.Instructions.Count; index++)
        {
            var instruction = routine.Instructions[index];
            transfer.Following = Following(routine, index);
            var statements = new List<string> { $"machine.Instruction(0x{instruction.Address:X});" };
            statements.AddRange(Statements(instruction, transfer));
            body.Add(statements);
        }

        return body;
    }

    private uint? Following(Routine routine, int index)
    {
        if (index + 1 < routine.Instructions.Count)
        {
            return routine.Instructions[index + 1].Address;
        }

        return null;
    }

    private IReadOnlyList<string> Statements(Instruction instruction, RoutineTransfer transfer)
    {
        try
        {
            return instructionWriter.Write(instruction, transfer);
        }
        catch (RecompilerGap gap)
        {
            return [$"throw new NotSupportedException(\"{Escaped(gap.Message)}\");"];
        }
    }

    private string Escaped(string text)
    {
        return text.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}
