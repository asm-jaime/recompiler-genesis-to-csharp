namespace Recompiler.Core;

public sealed record StorageField(uint Address, int Width, IReadOnlyList<uint> Routines, bool Read, bool Written);

public sealed class FieldGrouping(int maximumGap)
{
    public IEnumerable<IReadOnlyList<StorageField>> Group(IEnumerable<StorageField> fields)
    {
        var current = new List<StorageField>();
        var common = new HashSet<uint>();
        ulong end = 0;
        foreach (var field in fields.OrderBy(field => field.Address))
        {
            var entries = field.Routines.ToHashSet();
            var overlap = common.Intersect(entries).ToHashSet();
            if (field.Address < end || field.Address > end + (uint)maximumGap ||
                overlap.Count < 2 || overlap.Count * 2 < Math.Min(common.Count, entries.Count))
            {
                if (Related(current))
                {
                    yield return current;
                }

                current = [];
                common = entries;
            }
            else
            {
                common = overlap;
            }

            current.Add(field);
            end = (ulong)field.Address + (uint)field.Width;
        }

        if (Related(current))
        {
            yield return current;
        }
    }

    private bool Related(List<StorageField> fields)
    {
        return fields.Count >= 2 && fields.Any(field => field.Read) && fields.Any(field => field.Written);
    }
}
