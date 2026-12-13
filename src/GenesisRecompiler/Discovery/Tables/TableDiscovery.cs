using Recompiler.Core;

namespace GenesisRecompiler.Discovery;

public sealed class TableDiscovery : IAnalysisPass<RoutineMap, DataGroup>
{
    public IEnumerable<DataGroup> Discover(RoutineMap map)
    {
        var flow = new TableFlow(map);
        var uses = new List<TableUse>();
        foreach (var routine in map.Routines)
        {
            flow.Visit(routine, onAccess: (instruction, operand, table) =>
            {
                var offset = operand.Mode switch
                {
                    Decoding.AddressingMode.ProgramIndexed => 0,
                    _ => operand.Displacement
                };
                uses.Add(new TableUse(table, offset, instruction.Size, new DataAccess(routine.Entry, instruction, operand)));
            });
        }

        return new TableLayouts().Resolve(map, uses, flow.Accessors);
    }
}
