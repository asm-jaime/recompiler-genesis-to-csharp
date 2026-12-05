using FluentAssertions;
using GenesisRecompiler.Reference;
using GenesisRecompiler.Tests.Vectors;

namespace GenesisRecompiler.Tests;

public sealed class ReferenceProcessorTests
{
    [Test]
    public void reference_processor_should_match_every_sampled_vector()
    {
        // Arrange
        var vectors = new VectorSamples().Read();
        var bus = new VectorBus();
        var processor = new M68000Processor(bus);
        var failures = new List<string>();

        // Act
        foreach (var vector in vectors)
        {
            bus.Load(vector.Initial);
            processor.Load(vector.Initial.Registers, vector.Initial.Prefetch);
            processor.Step();
            var registers = processor.Snapshot();
            var registerDifference = Enumerable.Range(0, registers.Length).Where(index => registers[index] != vector.Final.Registers[index]);
            var ramDifference = vector.Final.Ram.Where(entry => bus.PeekWord(entry.Key) != entry.Value);
            if (registerDifference.Any() || ramDifference.Any())
            {
                failures.Add(vector.Name);
            }
        }

        // Assert
        vectors.Should().HaveCount(VectorSamples.Families * VectorSamples.PerFamily);
        failures.Should().BeEmpty();
    }
}
