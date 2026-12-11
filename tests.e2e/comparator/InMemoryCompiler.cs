using System.Reflection;
using GenesisRecompiler.Runtime;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace GenesisRecompiler.Comparator;

public sealed class InMemoryCompiler
{
    public Assembly Compile(string source)
    {
        var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));
        var references = platform.Append(MetadataReference.CreateFromFile(typeof(RecompiledMachine).Assembly.Location));
        var compilation = CSharpCompilation.Create("Recompiled" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        if (result.Success is false)
        {
            var errors = result.Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Take(10);
            throw new InvalidOperationException(string.Join("\n", errors));
        }

        return Assembly.Load(stream.ToArray());
    }
}
