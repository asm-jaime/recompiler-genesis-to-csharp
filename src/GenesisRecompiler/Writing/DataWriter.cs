using System.Text;
using GenesisRecompiler.Decoding;
using GenesisRecompiler.Discovery;

namespace GenesisRecompiler.Writing;

public sealed class DataWriter
{
    private readonly Dictionary<DataGroup, string> names = [];
    private readonly Dictionary<uint, Dictionary<Operand, string>> locations = [];
    private readonly Dictionary<uint, string> behaviours = [];
    private readonly Dictionary<string, string> views = [];

    public DataWriter(DataMap data)
    {
        foreach (var group in data.Groups)
        {
            var name = group switch
            {
                { Stride: 0 } => $"Ram{(ushort)group.Address:X4}",
                { ReadOnly: true } => $"RomTable{group.Address:X6}",
                { Address: >= 0xFF0000 } => $"Table{(ushort)group.Address:X4}",
                _ => $"Table{group.Address:X6}"
            };
            names.Add(group, name);
            views.Add(name, View(name, group));
            foreach (var field in group.Fields)
            {
                foreach (var access in field.Accesses)
                {
                    if (locations.TryGetValue(access.Entry, out var operands) is false)
                    {
                        operands = new Dictionary<Operand, string>(ReferenceEqualityComparer.Instance);
                        locations.Add(access.Entry, operands);
                    }

                    var view = $"program.{name}";
                    if (field.ElementCount > 1)
                    {
                        operands[access.Operand] = $"{view}.ByteAt({RecordAddress(access.Operand, field)})";
                        continue;
                    }

                    if (group.Stride > 0)
                    {
                        view += $".At({RecordAddress(access.Operand, field)})";
                    }

                    operands[access.Operand] = $"{view}.{field.Size}{field.Offset:X2}Location";
                }
            }
        }

        foreach (var (entry, groups) in data.GroupsByRoutine)
        {
            behaviours[entry] = groups switch
            {
                [var group] => $"{names[group]}Operations",
                _ => "SharedOperations"
            };
        }
    }

    private string RecordAddress(Operand operand, DataField field)
    {
        var longIndex = operand.LongIndex.ToString().ToLowerInvariant();
        var address = operand.Mode switch
        {
            AddressingMode.Indexed => $"machine.Indexed({operand.Register}, 0, {operand.IndexRegister}, {longIndex}).Address",
            AddressingMode.ProgramIndexed => $"machine.ProgramIndexed(0x{operand.Value & RomImage.AddressMask:X}, {operand.IndexRegister}, {longIndex}).Address",
            AddressingMode.PostIncrement => $"machine.PostIncrement({operand.Register}, RecompiledSize.{field.Size}).Address",
            _ => $"machine.AddressRegisters[{operand.Register}]"
        };
        if (operand.Mode is AddressingMode.Indirect or AddressingMode.Displacement or AddressingMode.PostIncrement && field.Offset != operand.Displacement)
        {
            return $"unchecked({address} - {field.Offset - operand.Displacement}u)";
        }

        return address;
    }

    public IReadOnlyDictionary<string, string> Views => views;

    public string ViewName(DataGroup group) => names[group];

    public string? Behaviour(uint entry) => behaviours.GetValueOrDefault(entry);

    public IReadOnlyDictionary<Operand, string>? Locations(uint entry) => locations.GetValueOrDefault(entry);

    public string Method(uint entry)
    {
        if (behaviours.TryGetValue(entry, out var behaviour))
        {
            return $"{behaviour}.Routine{entry:X6}";
        }

        return $"Routine{entry:X6}";
    }

    public void WriteConstructor(StringBuilder source, string className)
    {
        var operations = behaviours.Values.Distinct().Order(StringComparer.Ordinal).ToList();
        source.Append("    private readonly RecompiledMachine machine;\n");
        foreach (var name in views.Keys.Concat(operations))
        {
            source.Append($"    public {name} {name} {{ get; }}\n");
        }

        source.Append($"\n    public {className}(RecompiledMachine machine)\n    {{\n        this.machine = machine;\n");
        foreach (var name in views.Keys)
        {
            source.Append($"        {name} = new {name}(machine);\n");
        }

        foreach (var name in operations)
        {
            source.Append($"        {name} = new {name}(this, machine);\n");
        }

        source.Append("    }\n\n");
    }

    private string View(string name, DataGroup group)
    {
        var source = new StringBuilder();
        source.Append($"public sealed class {name}(RecompiledMachine machine)\n{{\n");
        var indent = "    ";
        if (group.Stride > 0)
        {
            source.Append($"    public const uint Stride = {group.Stride};\n\n");
            source.Append($"    public Record Entry(uint index) => At(unchecked(0x{group.Address:X}u + index * Stride));\n\n");
            source.Append("    public Record At(uint address) => new(machine, address);\n\n");
            if (group.Fields.Any(field => field.ElementCount > 1))
            {
                source.Append("    public RecompiledLocation ByteAt(uint cursor) => machine.Absolute(cursor);\n\n");
            }

            source.Append("    public readonly struct Record(RecompiledMachine machine, uint address)\n    {\n");
            indent += "    ";
        }

        foreach (var field in group.Fields)
        {
            if (field.ElementCount > 1)
            {
                WriteByteIndexer(source, field.ElementCount, group.ReadOnly);
                continue;
            }

            var type = field.Size switch
            {
                OperandSize.Byte => "byte",
                OperandSize.Word => "ushort",
                OperandSize.Long => "uint",
                _ => throw new ArgumentOutOfRangeException(nameof(group))
            };
            var property = $"{field.Size}{field.Offset:X2}";
            var address = $"0x{group.Address + (uint)field.Offset:X}";
            if (group.Stride > 0)
            {
                address = $"unchecked(address + {field.Offset}u)";
            }

            source.Append($"{indent}public RecompiledLocation {property}Location => machine.Absolute({address});\n");
            source.Append($"{indent}public {type} {property}\n{indent}{{\n");
            source.Append($"{indent}    get => ({type})machine.Read({property}Location, RecompiledSize.{field.Size});\n");
            if (group.ReadOnly is false)
            {
                source.Append($"{indent}    set => machine.Write({property}Location, RecompiledSize.{field.Size}, value);\n");
            }

            source.Append($"{indent}}}\n");
        }

        if (group.Stride > 0)
        {
            source.Append("    }\n");
        }

        source.Append("}\n");
        return source.ToString();
    }

    private void WriteByteIndexer(StringBuilder source, int count, bool readOnly)
    {
        source.Append($"        public const int ByteCount = {count};\n\n");
        source.Append("        private RecompiledLocation Element(int index)\n        {\n");
        source.Append("            if ((uint)index >= ByteCount)\n            {\n");
        source.Append("                throw new ArgumentOutOfRangeException(nameof(index));\n            }\n\n");
        source.Append("            return machine.Absolute(unchecked(address + (uint)index));\n        }\n\n");
        source.Append("        public byte this[int index]\n        {\n");
        source.Append("            get => (byte)machine.Read(Element(index), RecompiledSize.Byte);\n");
        if (readOnly is false)
        {
            source.Append("            set => machine.Write(Element(index), RecompiledSize.Byte, value);\n");
        }

        source.Append("        }\n");
    }
}
