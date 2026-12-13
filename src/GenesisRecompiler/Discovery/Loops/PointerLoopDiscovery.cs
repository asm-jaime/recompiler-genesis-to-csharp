using Recompiler.Core;

namespace GenesisRecompiler.Discovery;

public sealed class PointerLoopDiscovery : IAnalysisPass<RoutineMap, DataGroup>
{
    public IEnumerable<DataGroup> Discover(RoutineMap map)
    {
        var flow = new TableFlow(map);
        var uses = new List<TableUse>();
        foreach (var routine in map.Routines)
        {
            var walks = new PointerLoops(map, routine);
            var loops = new CountedLoops().Find(routine);
            if (loops.Count == 0)
            {
                continue;
            }

            flow.Visit(routine, beforeJoin: (address, registers) =>
            {
                if (loops.TryGetValue(address, out var loop))
                {
                    uses.AddRange(walks.Uses(loop, registers));
                }
            });
        }

        var groups = new TableLayouts().Resolve(map, uses, flow.Accessors);
        return groups.Select(group => group with { FromLoop = true });
    }
}
