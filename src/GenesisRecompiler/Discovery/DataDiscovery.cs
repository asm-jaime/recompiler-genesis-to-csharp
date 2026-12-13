using GenesisRecompiler.Decoding;

namespace GenesisRecompiler.Discovery;

public sealed class DataDiscovery
{
    private const int RamLength = 65536;
    private const int MaximumGap = 4;
    private const int MinimumReadersOrWriters = 2;

    public DataMap Discover(RoutineMap map)
    {
        var accesses = new List<MemoryAccess>();
        foreach (var routine in map.Routines)
        {
            foreach (var instruction in routine.Instructions)
            {
                if (instruction.Size == OperandSize.None || instruction.Operation is Operation.LoadEffectiveAddress
                    or Operation.PushEffectiveAddress or Operation.MovePeripheral or Operation.MoveMultiple)
                {
                    continue;
                }

                if (instruction.Source is { Mode: AddressingMode.AbsoluteLong or AddressingMode.AbsoluteShort } source)
                {
                    accesses.Add(new MemoryAccess(source.Value, instruction.Size, new DataAccess(routine.Entry, instruction, source)));
                }

                if (instruction.Destination is { Mode: AddressingMode.AbsoluteLong or AddressingMode.AbsoluteShort } destination)
                {
                    accesses.Add(new MemoryAccess(destination.Value, instruction.Size, new DataAccess(routine.Entry, instruction, destination)));
                }
            }
        }

        var groups = Groups(accesses.Where(access => (access.Address & RomImage.AddressMask) >= RomImage.WorkRamStart).ToList());
        groups.AddRange(new TableDiscovery().Discover(map));
        return new DataMap(groups);
    }

    private List<DataGroup> Groups(List<MemoryAccess> accesses)
    {
        var sharedSites = accesses.GroupBy(access => access.Use.Site)
            .Where(site => site.Select(access => access.Use.Entry).Distinct().Count() > 1)
            .Select(site => site.Key).ToHashSet();
        var claims = new int[RamLength];
        var locations = accesses.GroupBy(access => (access.Address, access.Size)).OrderBy(group => group.Key.Address)
            .Select(group => (group.Key.Address, Field: new DataField((ushort)group.Key.Address, group.Key.Size, group.Select(access => access.Use).ToList()))).ToList();
        foreach (var location in locations)
        {
            var start = location.Field.Offset;
            for (var index = start; index < start + location.Field.Width; index++)
            {
                claims[index % RamLength]++;
            }
        }

        var groups = new List<DataGroup>();
        var fields = new List<DataField>();
        var common = new HashSet<uint>();
        var address = 0u;
        var end = 0u;
        void Finish()
        {
            if (fields.Count >= 2 && fields.Any(field => field.Accesses.Any(access => access.Read))
                && fields.Any(field => field.Accesses.Any(access => access.Written)))
            {
                groups.Add(new DataGroup(address, 0, fields));
            }
        }

        foreach (var location in locations)
        {
            var (current, field) = location;
            var start = field.Offset;
            var width = field.Width;
            if (start + width > RamLength || width > 1 && start % 2 != 0 || Enumerable.Range(start, width).Any(index => claims[index] != 1))
            {
                continue;
            }

            var entries = field.Accesses.Where(access => sharedSites.Contains(access.Site) is false).Select(access => access.Entry).ToHashSet();
            var overlap = common.Intersect(entries).ToHashSet();
            if (fields.Count == 0 || current - end > MaximumGap || current >> 16 != address >> 16
                || overlap.Count < MinimumReadersOrWriters || overlap.Count * 2 < Math.Min(common.Count, entries.Count))
            {
                Finish();
                address = current;
                fields = [];
                common = entries;
            }
            else
            {
                common = overlap;
            }

            fields.Add(field with { Offset = (int)(current - address) });
            end = current + (uint)width;
        }

        Finish();
        return groups;
    }

    private sealed record MemoryAccess(uint Address, OperandSize Size, DataAccess Use);
}
