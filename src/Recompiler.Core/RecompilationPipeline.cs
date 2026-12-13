namespace Recompiler.Core;

public interface IAnalysisPass<in TProgram, out TFinding>
{
    IEnumerable<TFinding> Discover(TProgram program);
}

public sealed record Compilation<TProgram, TAnalysis>(TProgram Program, TAnalysis Analysis);

public sealed class RecompilationPipeline<TProgram, TFinding, TAnalysis>(
    Func<byte[], TProgram> decode,
    IEnumerable<IAnalysisPass<TProgram, TFinding>> passes,
    Func<IEnumerable<TFinding>, TAnalysis> resolve)
{
    private readonly IAnalysisPass<TProgram, TFinding>[] stages = passes.ToArray();

    public Compilation<TProgram, TAnalysis> Compile(byte[] image)
    {
        return Analyze(decode(image));
    }

    public Compilation<TProgram, TAnalysis> Analyze(TProgram program)
    {
        var findings = stages.SelectMany(stage => stage.Discover(program)).ToArray();
        return new Compilation<TProgram, TAnalysis>(program, resolve(findings));
    }
}
