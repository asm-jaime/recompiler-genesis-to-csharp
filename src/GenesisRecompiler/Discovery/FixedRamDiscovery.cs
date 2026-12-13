using GenesisRecompiler.Decoding;
using Recompiler.Core;

namespace GenesisRecompiler.Discovery;

public sealed class FixedRamDiscovery : IAnalysisPass<RoutineMap, DataGroup>
{
    private const int RamLength = 65536;
    private const int MaximumGap = 4;

    public IEnumerable<DataGroup> Discover(RoutineMap map)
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

        return Groups(accesses.Where(access => (access.Address & RomImage.AddressMask) >= RomImage.WorkRamStart).ToList());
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

        var candidates = new List<StorageField>();
        var byAddress = new Dictionary<uint, DataField>();
        foreach (var (address, field) in locations)
        {
            var start = field.Offset;
            if (start + field.Width > RamLength || field.Width > 1 && start % 2 != 0 ||
                Enumerable.Range(start, field.Width).Any(index => claims[index] != 1))
            {
                continue;
            }

            var entries = field.Accesses.Where(access => sharedSites.Contains(access.Site) is false).Select(access => access.Entry).ToList();
            candidates.Add(new StorageField(address, field.Width, entries, field.Accesses.Any(access => access.Read), field.Accesses.Any(access => access.Written)));
            byAddress.Add(address, field);
        }

        var grouping = new FieldGrouping(MaximumGap);
        var groups = new List<DataGroup>();
        foreach (var bank in candidates.GroupBy(field => field.Address / RamLength))
        {
            foreach (var cluster in grouping.Group(bank))
            {
                var start = cluster[0].Address;
                var fields = cluster.Select(field => byAddress[field.Address] with { Offset = (int)(field.Address - start) }).ToList();
                groups.Add(new DataGroup(start, 0, fields));
            }
        }

        return groups;
    }

    private sealed record MemoryAccess(uint Address, OperandSize Size, DataAccess Use);
}
