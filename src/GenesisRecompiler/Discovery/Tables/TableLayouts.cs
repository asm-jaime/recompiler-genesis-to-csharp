using GenesisRecompiler.Decoding;

namespace GenesisRecompiler.Discovery;

internal sealed record TableUse(TableAddress Table, int Offset, OperandSize Size, DataAccess Access, int Elements = 1);

internal sealed class TableLayouts
{
    public IEnumerable<DataGroup> Resolve(RoutineMap map, IEnumerable<TableUse> uses, IReadOnlyDictionary<uint, TableAddress> accessors)
    {
        var helpers = accessors.ToLookup(pair => pair.Value.Address);
        foreach (var group in uses.Where(use => InMemory(map, use.Table)).GroupBy(use => use.Table.Address).OrderBy(group => group.Key))
        {
            var candidates = group.Select(use => use.Table).Concat(helpers[group.Key].Select(pair => pair.Value)).Distinct().ToList();
            if (candidates is not [var table] ||
                table.Address < RomImage.WorkRamStart && Enumerable.Range(0, table.Stride).Any(offset => map.IsCode(table.Address + (uint)offset)))
            {
                continue;
            }

            var fields = Fields(table, group);
            if (fields.Count > 0)
            {
                yield return new DataGroup(table.Address, table.Stride, fields) { Accessors = helpers[group.Key].Select(pair => pair.Key).ToList() };
            }
        }
    }

    private bool InMemory(RoutineMap map, TableAddress table)
    {
        return table.Address >= RomImage.WorkRamStart ||
            table.Address >= RomImage.CodeStart && table.Address + table.Stride <= map.RomLength;
    }

    private List<DataField> Fields(TableAddress table, IEnumerable<TableUse> uses)
    {
        var candidates = uses.GroupBy(use => (use.Offset, use.Size, use.Elements))
            .Select(group => new DataField(group.Key.Offset, group.Key.Size, group.Select(use => use.Access).ToList()) { ElementCount = group.Key.Elements })
            .OrderBy(field => field.Offset).ToList();
        var claims = new int[table.Stride];
        foreach (var field in candidates)
        {
            for (var index = field.Offset; index < field.Offset + field.Width && index < table.Stride; index++)
            {
                claims[index]++;
            }
        }

        return candidates.Where(field => field.Offset + field.Width <= table.Stride &&
            Enumerable.Range(field.Offset, field.Width).All(index => claims[index] == 1) &&
            (table.Address >= RomImage.WorkRamStart || field.Accesses.All(access => access.Written is false))).ToList();
    }
}
