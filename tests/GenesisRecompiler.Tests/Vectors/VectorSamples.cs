namespace GenesisRecompiler.Tests.Vectors;

public sealed class VectorSamples
{
    public const int Families = 127;
    public const int PerFamily = 20;

    public IReadOnlyList<InstructionVector> Read()
    {
        return new VectorReader().Read(Path.Combine(AppContext.BaseDirectory, "Vectors", "samples.json.bin")).ToList();
    }
}
