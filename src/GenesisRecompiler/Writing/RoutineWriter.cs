using System.Text;
using GenesisRecompiler.Decoding;
using GenesisRecompiler.Discovery;

namespace GenesisRecompiler.Writing;

public sealed class RoutineWriter
{
    private const string MethodIndent = "    ";
    private const string StatementIndent = "        ";

    private readonly InstructionWriter instructionWriter = new("machine");

    public string Write(RoutineMap map, string className)
    {
        var entries = map.Entries.ToHashSet();
        var source = new StringBuilder();
        source.Append("using System;\nusing GenesisRecompiler.Runtime;\n\n");
        source.Append($"public sealed class {className}(RecompiledMachine machine)\n{{\n");
        WriteDispatcher(source, map);
        foreach (var routine in map.Routines)
        {
            source.Append('\n');
            WriteRoutine(source, routine, entries);
        }

        source.Append("}\n");
        return source.ToString();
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

    private void WriteRoutine(StringBuilder source, Routine routine, IReadOnlySet<uint> entries)
    {
        var addresses = routine.Instructions.Select(instruction => instruction.Address).ToHashSet();
        var labels = new SortedSet<uint>(routine.JumpTargets.Where(addresses.Contains));
        var transfer = new RoutineTransfer(addresses, entries, labels);
        CollectLabels(routine, transfer);
        var body = WriteInstructions(routine, transfer);
        source.Append($"{MethodIndent}public void Routine{routine.Entry:X6}()\n{MethodIndent}{{\n");
        for (var index = 0; index < routine.Instructions.Count; index++)
        {
            var address = routine.Instructions[index].Address;
            if (labels.Contains(address))
            {
                source.Append($"{MethodIndent}{transfer.Label(address)}:\n");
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
