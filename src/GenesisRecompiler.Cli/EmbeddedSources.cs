using System.Reflection;

namespace GenesisRecompiler.Cli;

public sealed class EmbeddedSources
{
    public IReadOnlyDictionary<string, string> Read()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var sources = new Dictionary<string, string>();
        foreach (var name in assembly.GetManifestResourceNames())
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            sources[name.Replace('\\', '/')] = reader.ReadToEnd();
        }

        return sources;
    }
}
