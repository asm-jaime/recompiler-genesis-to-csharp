namespace GenesisRecompiler.Discovery;

public sealed class DataDiscovery
{
    public DataMap Discover(RoutineMap map) => new GenesisPipeline().Analyze(map).Analysis;
}
