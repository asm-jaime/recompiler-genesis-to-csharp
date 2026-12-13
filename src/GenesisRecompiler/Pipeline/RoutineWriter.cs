using GenesisRecompiler.Discovery;
using Recompiler.Core;

namespace GenesisRecompiler.Writing;

public sealed class RoutineWriter
{
    private readonly RoutineSourceWriter writer = new();

    public string Write(RoutineMap map, string className)
    {
        return writer.Write(new GenesisPipeline().Analyze(map), className);
    }

    public IReadOnlyDictionary<string, string> WriteFiles(RoutineMap map, string className, DataMap? data = null)
    {
        if (data is not null)
        {
            return writer.WriteFiles(new Compilation<RoutineMap, DataMap>(map, data), className);
        }

        return writer.WriteFiles(new GenesisPipeline().Analyze(map), className);
    }
}
