using GenesisRecompiler.Discovery;
using Recompiler.Core;

namespace GenesisRecompiler;

public sealed class GenesisPipeline(IEnumerable<IAnalysisPass<RoutineMap, DataGroup>> passes)
{
    private readonly RecompilationPipeline<RoutineMap, DataGroup, DataMap> pipeline =
        new(new RoutineDiscovery().Discover, passes, new DataLayouts().Resolve);

    public GenesisPipeline() : this([new FixedRamDiscovery(), new TableDiscovery(), new PointerLoopDiscovery()])
    {
    }

    public Compilation<RoutineMap, DataMap> Compile(byte[] rom) => pipeline.Compile(rom);

    public Compilation<RoutineMap, DataMap> Analyze(RoutineMap program) => pipeline.Analyze(program);
}
