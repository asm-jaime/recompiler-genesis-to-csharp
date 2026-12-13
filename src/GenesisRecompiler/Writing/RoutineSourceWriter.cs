using System.Text;
using Recompiler.Core;
using GenesisRecompiler.Decoding;
using GenesisRecompiler.Discovery;

namespace GenesisRecompiler.Writing;

public sealed class RoutineSourceWriter
{
    private const string MethodIndent = "    ";
    private const string StatementIndent = "        ";
    private const int TableRowLength = 12;

    private const string Imports = "using System;\nusing GenesisRecompiler.Runtime;\nusing GenesisRecompiler.Runtime.Video;\n\n";

    public string Write(Compilation<RoutineMap, DataMap> compilation, string className)
    {
        return Imports + string.Join("\n", Sources(compilation.Program, className, compilation.Analysis).Values);
    }

    public IReadOnlyDictionary<string, string> WriteFiles(Compilation<RoutineMap, DataMap> compilation, string className)
    {
        return Sources(compilation.Program, className, compilation.Analysis).ToDictionary(file => file.Key, file => Imports + file.Value);
    }

    private Dictionary<string, string> Sources(RoutineMap map, string className, DataMap dataMap)
    {
        var data = new DataWriter(dataMap);
        var files = data.Views.ToDictionary(view => $"Data/{view.Key}.cs", view => view.Value);
        var entries = map.Entries.ToHashSet();
        var source = new StringBuilder();
        source.Append($"public sealed class {className} : IRecompiledProgram\n{{\n");
        data.WriteConstructor(source, className);
        var resumePoints = map.Routines.ToDictionary(routine => routine.Entry, ResumePoints);
        WriteRun(source);
        source.Append('\n');
        WriteResume(source, map, resumePoints);
        source.Append('\n');
        WriteDispatcher(source, map, data);
        foreach (var group in map.Routines.GroupBy(routine => data.Behaviour(routine.Entry)))
        {
            var destination = source;
            if (group.Key is not null)
            {
                destination = new StringBuilder();
                destination.Append($"public sealed class {group.Key}({className} program, RecompiledMachine machine)\n{{\n");
            }

            foreach (var routine in group)
            {
                destination.Append('\n');
                WriteRoutine(destination, routine, entries, resumePoints[routine.Entry], data);
            }

            if (group.Key is not null)
            {
                destination.Append("}\n");
                files.Add($"Behaviour/{group.Key}.cs", destination.ToString());
            }
        }

        source.Append("}\n");
        files.Add($"{className}.cs", source.ToString());
        return files;
    }

    private SortedSet<uint> ResumePoints(Routine routine)
    {
        var addresses = routine.Instructions.Select(instruction => instruction.Address).ToHashSet();
        var transfers = routine.Instructions.Where(EndsBlock).ToList();
        var branchTargets = transfers.Where(instruction => instruction.Operation is Operation.Branch or Operation.DecrementAndBranch)
            .Select(instruction => instruction.Target & 0xFFFFFF);
        var points = new SortedSet<uint>(transfers.Select(instruction => instruction.Next).Concat(branchTargets).Concat(routine.JumpTargets));
        points.UnionWith(transfers.Where(instruction => instruction.Operation == Operation.ReturnFromException).Select(instruction => instruction.Address));
        points.RemoveWhere(point => addresses.Contains(point) is false || point == routine.Entry);
        return points;
    }

    private bool EndsBlock(Instruction instruction)
    {
        return instruction.Operation is Operation.Branch or Operation.DecrementAndBranch or Operation.BranchToSubroutine
            or Operation.JumpToSubroutine or Operation.Jump or Operation.Return or Operation.ReturnAndRestore or Operation.ReturnFromException
            or Operation.Trap or Operation.TrapOnOverflow or Operation.Check;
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

    private void WriteDispatcher(StringBuilder source, RoutineMap map, DataWriter data)
    {
        source.Append($"{MethodIndent}public void Call(uint target)\n{MethodIndent}{{\n");
        source.Append($"{StatementIndent}switch (target & 0xFFFFFF)\n{StatementIndent}{{\n");
        foreach (var entry in map.Entries)
        {
            source.Append($"{StatementIndent}    case 0x{entry:X}:\n");
            source.Append($"{StatementIndent}        {data.Method(entry)}();\n");
            source.Append($"{StatementIndent}        return;\n");
        }

        foreach (var copy in map.RamCopies)
        {
            source.Append($"{StatementIndent}    case 0x{copy.RamAddress:X} when machine.HoldsCopy(0x{copy.RamAddress:X}, 0x{copy.RomAddress:X}, 0x{copy.Length:X}):\n");
            source.Append($"{StatementIndent}        {data.Method(copy.RomAddress)}();\n");
            source.Append($"{StatementIndent}        return;\n");
        }

        source.Append($"{StatementIndent}}}\n\n");
        source.Append($"{StatementIndent}machine.CallExternal(target);\n");
        source.Append($"{MethodIndent}}}\n");
    }

    private void WriteRoutine(StringBuilder source, Routine routine, IReadOnlySet<uint> entries, SortedSet<uint> resumePoints, DataWriter data)
    {
        var addresses = routine.Instructions.Select(instruction => instruction.Address).ToHashSet();
        var labels = new SortedSet<uint>(routine.JumpTargets.Where(addresses.Contains));
        var prefix = "";
        var program = "this";
        if (data.Behaviour(routine.Entry) is not null)
        {
            prefix = "program.";
            program = "program";
        }

        var instructions = new InstructionWriter("machine", data.Locations(routine.Entry));
        var transfer = new RoutineTransfer(addresses, entries, labels, data.Method, prefix);
        var startsBelowEntry = routine.Instructions.Count > 0 && routine.Instructions[0].Address != routine.Entry;
        if (startsBelowEntry)
        {
            labels.Add(routine.Entry);
        }

        WriteInstructions(routine, transfer, new HashSet<uint>(), instructions, program);
        var body = WriteInstructions(routine, transfer, new HashSet<uint>(labels.Concat(resumePoints)), instructions, program);
        WriteSignature(source, routine, resumePoints, labels, transfer);
        if (startsBelowEntry)
        {
            source.Append($"{StatementIndent}goto {transfer.Label(routine.Entry)};\n");
        }

        for (var index = 0; index < routine.Instructions.Count; index++)
        {
            var address = routine.Instructions[index].Address;
            if (labels.Contains(address))
            {
                source.Append($"{MethodIndent}{transfer.Label(address)}:\n");
            }

            if (resumePoints.Contains(address) && labels.Contains(address) is false)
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

    private void WriteSignature(StringBuilder source, Routine routine, SortedSet<uint> resumePoints, SortedSet<uint> labels, RoutineTransfer transfer)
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
            source.Append($"{StatementIndent}        goto {ResumeTarget(point, labels, transfer)};\n");
        }

        source.Append($"{StatementIndent}}}\n\n");
    }

    private string ResumeTarget(uint address, SortedSet<uint> labels, RoutineTransfer transfer)
    {
        if (labels.Contains(address))
        {
            return transfer.Label(address);
        }

        return ResumeLabel(address);
    }

    private string ResumeLabel(uint address)
    {
        return $"Resume{address:X6}";
    }

    private List<List<string>> WriteInstructions(Routine routine, RoutineTransfer transfer, IReadOnlySet<uint> joins,
        InstructionWriter instructions, string program)
    {
        var body = new List<List<string>>();
        var registers = new AddressRegisterValues();
        for (var index = 0; index < routine.Instructions.Count; index++)
        {
            var instruction = routine.Instructions[index];
            if (joins.Contains(instruction.Address) || index > 0 && ForgetsRegisters(routine.Instructions[index - 1]))
            {
                registers = new AddressRegisterValues();
            }

            transfer.Following = Following(routine, index);
            var statements = new List<string> { $"machine.Instruction(0x{instruction.Address:X}, {program});" };
            statements.AddRange(Statements(instruction, transfer, registers, instructions));
            body.Add(statements);
            registers.Update(instruction, LoadedAddress(instruction));
        }

        return body;
    }

    private bool ForgetsRegisters(Instruction instruction)
    {
        return EndsBlock(instruction) || instruction.Operation == Operation.Stop;
    }

    private uint? LoadedAddress(Instruction instruction)
    {
        return instruction switch
        {
            { Operation: Operation.LoadEffectiveAddress, Source.Mode: AddressingMode.AbsoluteLong or AddressingMode.AbsoluteShort } => instruction.Source.Value,
            { Operation: Operation.MoveAddress, Size: OperandSize.Long, Source.Mode: AddressingMode.Immediate } => instruction.Source.Value,
            _ => null
        };
    }

    private uint? Following(Routine routine, int index)
    {
        if (index + 1 < routine.Instructions.Count)
        {
            return routine.Instructions[index + 1].Address;
        }

        return null;
    }

    private IReadOnlyList<string> Statements(Instruction instruction, RoutineTransfer transfer, AddressRegisterValues registers, InstructionWriter instructionWriter)
    {
        try
        {
            return instructionWriter.Write(instruction, transfer, registers);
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
