namespace GenesisRecompiler.Discovery;

internal sealed class DataLayouts
{
    public DataMap Resolve(IEnumerable<DataGroup> findings)
    {
        var groups = findings.Where(group => group.Stride == 0).OrderBy(group => group.Address).ToList();
        var tables = findings.Where(group => group.Stride > 0).GroupBy(group => group.Address).OrderBy(table => table.Key);
        foreach (var table in tables)
        {
            var preferred = table.OrderBy(group => group.FromLoop).First();
            var compatible = table.Where(group => group.Stride == preferred.Stride);
            var fields = preferred.Fields.ToList();
            foreach (var group in compatible.Where(group => group != preferred))
            {
                foreach (var field in group.Fields)
                {
                    Include(fields, field);
                }
            }

            groups.Add(preferred with { Fields = fields.OrderBy(field => field.Offset).ToList() });
        }

        return new DataMap(groups);
    }

    private void Include(List<DataField> fields, DataField candidate)
    {
        var index = fields.FindIndex(field => field.Offset < candidate.Offset + candidate.Width && candidate.Offset < field.Offset + field.Width);
        if (index < 0)
        {
            fields.Add(candidate);
            return;
        }

        var existing = fields[index];
        if (existing.Offset == candidate.Offset && existing.Size == candidate.Size && existing.ElementCount == candidate.ElementCount)
        {
            fields[index] = existing with { Accesses = existing.Accesses.Concat(candidate.Accesses).ToList() };
        }
    }
}
