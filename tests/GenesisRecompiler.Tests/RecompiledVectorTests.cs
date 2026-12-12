using System.Text;
using FluentAssertions;
using GenesisRecompiler.Decoding;
using GenesisRecompiler.Runtime;
using GenesisRecompiler.Tests.Vectors;
using GenesisRecompiler.Writing;

namespace GenesisRecompiler.Tests;

public sealed class RecompiledVectorTests
{
    private const ushort SupervisorFlag = 0x2000;

    [Test]
    public void recompiled_instructions_should_match_the_vectors_or_refuse_by_name()
    {
        // Arrange
        var vectors = new VectorSamples().Read();

        // Act
        var mismatches = Check(vectors);

        // Assert
        mismatches.Should().BeEmpty();
    }

    [Test]
    public void movep_should_match_all_word_and_long_vectors()
    {
        // Arrange
        var vectors = new VectorSamples().Read().Where(vector => Family(vector) is "MOVEP.w" or "MOVEP.l").ToList();

        // Act
        var mismatches = Check(vectors, requireMatch: true);

        // Assert
        vectors.Count(vector => Family(vector) == "MOVEP.w").Should().Be(VectorSamples.PerFamily);
        vectors.Count(vector => Family(vector) == "MOVEP.l").Should().Be(VectorSamples.PerFamily);
        mismatches.Should().BeEmpty();
    }

    [Test]
    public void abcd_and_sbcd_should_match_all_decimal_vectors()
    {
        // Arrange
        var vectors = new VectorSamples().Read().Where(vector => Family(vector) is "ABCD" or "SBCD").ToList();

        // Act
        var mismatches = Check(vectors, requireMatch: true);

        // Assert
        vectors.Count(vector => Family(vector) == "ABCD").Should().Be(VectorSamples.PerFamily);
        vectors.Count(vector => Family(vector) == "SBCD").Should().Be(VectorSamples.PerFamily);
        mismatches.Should().BeEmpty();
    }

    [Test]
    public void nbcd_should_match_all_negate_decimal_vectors()
    {
        // Arrange
        var vectors = new VectorSamples().Read().Where(vector => Family(vector) == "NBCD").ToList();

        // Act
        var mismatches = Check(vectors, requireMatch: true);

        // Assert
        vectors.Should().HaveCount(VectorSamples.PerFamily);
        mismatches.Should().BeEmpty();
    }

    [Test]
    public void trap_and_trapv_should_match_all_vectors()
    {
        // Arrange
        var vectors = new VectorSamples().Read().Where(vector => Family(vector) is "TRAP" or "TRAPV").ToList();

        // Act
        var mismatches = Check(vectors, requireMatch: true);

        // Assert
        vectors.Count(vector => Family(vector) == "TRAP").Should().Be(VectorSamples.PerFamily);
        vectors.Count(vector => Family(vector) == "TRAPV").Should().Be(VectorSamples.PerFamily);
        mismatches.Should().BeEmpty();
    }

    [Test]
    public void rte_should_match_all_exception_return_vectors()
    {
        // Arrange
        var vectors = new VectorSamples().Read().Where(vector => Family(vector) == "RTE").ToList();

        // Act
        var mismatches = Check(vectors, requireMatch: true);

        // Assert
        vectors.Should().HaveCount(VectorSamples.PerFamily);
        mismatches.Should().BeEmpty();
    }

    [Test]
    public void chk_should_match_all_bounds_check_vectors()
    {
        // Arrange
        var vectors = new VectorSamples().Read().Where(vector => Family(vector) == "CHK").ToList();

        // Act
        var mismatches = Check(vectors, requireMatch: true);

        // Assert
        vectors.Should().HaveCount(VectorSamples.PerFamily);
        mismatches.Should().BeEmpty();
    }

    public List<string> Check(IReadOnlyList<InstructionVector> vectors, bool requireMatch = false)
    {
        var decoder = new InstructionDecoder();
        var writer = new InstructionWriter("machine");
        var source = new StringBuilder("using GenesisRecompiler.Runtime;\n\npublic sealed class VectorPrograms\n{\n");
        var outcomes = new List<string>();
        var mismatches = new List<string>();
        var runnable = new List<int>();
        for (var index = 0; index < vectors.Count; index++)
        {
            var memory = new VectorMemory(vectors[index].Initial);
            var instruction = decoder.Decode(memory, memory.InstructionAddress);
            try
            {
                var statements = writer.Write(instruction, new VectorTransfer());
                source.Append($"    public uint Vector{index}(RecompiledMachine machine)\n    {{\n");
                source.Append($"        machine.Instruction(0x{instruction.Address:X});\n");
                foreach (var statement in statements)
                {
                    source.Append($"        {statement}\n");
                }

                source.Append("    }\n\n");
                runnable.Add(index);
            }
            catch (RecompilerGap gap)
            {
                if (requireMatch)
                {
                    mismatches.Add($"{vectors[index].Name}: {gap.Message}");
                }

                outcomes.Add($"{Family(vectors[index])}: not recompiled ({instruction.Operation})");
            }
        }

        source.Append("}\n");
        var programs = new InMemoryCompiler().Compile(source.ToString()).GetType("VectorPrograms")!;
        var instance = Activator.CreateInstance(programs);
        foreach (var index in runnable)
        {
            var vector = vectors[index];
            var memory = new VectorRuntimeMemory(vector.Initial);
            var machine = Machine(vector.Initial, memory);
            try
            {
                var next = (uint)programs.GetMethod($"Vector{index}")!.Invoke(instance, [machine])!;
                var difference = Difference(vector, machine, memory, next);
                if (difference is null)
                {
                    outcomes.Add($"{Family(vector)}: match");
                }
                else
                {
                    mismatches.Add($"{vector.Name}: {difference}");
                }
            }
            catch (System.Reflection.TargetInvocationException failure) when (requireMatch is false && failure.InnerException is RecompiledAddressError or NotSupportedException)
            {
                outcomes.Add($"{Family(vector)}: refused ({failure.InnerException!.GetType().Name})");
            }
            catch (System.Reflection.TargetInvocationException failure)
            {
                mismatches.Add($"{vector.Name}: {failure.InnerException}");
            }
        }

        foreach (var group in outcomes.GroupBy(outcome => outcome.Substring(outcome.IndexOf(':') + 2)).OrderByDescending(group => group.Count()))
        {
            TestContext.Out.WriteLine($"{group.Count(),5} {group.Key}: {string.Join(" ", group.Select(outcome => outcome[..outcome.IndexOf(':')]).Distinct())}");
        }

        return mismatches;
    }

    private RecompiledMachine Machine(VectorState state, IRecompiledMemory memory)
    {
        var machine = new RecompiledMachine(memory);
        for (var index = 0; index < 8; index++)
        {
            machine.DataRegisters[index] = state.Registers[index];
        }

        for (var index = 0; index < 7; index++)
        {
            machine.AddressRegisters[index] = state.Registers[8 + index];
        }

        machine.Status = (ushort)state.Registers[17];
        if ((machine.Status & SupervisorFlag) != 0)
        {
            machine.AddressRegisters[7] = state.Registers[16];
            machine.UserStackPointer = state.Registers[15];
        }
        else
        {
            machine.AddressRegisters[7] = state.Registers[15];
            machine.UserStackPointer = state.Registers[16];
        }

        return machine;
    }

    private string? Difference(InstructionVector vector, RecompiledMachine machine, VectorRuntimeMemory memory, uint next)
    {
        var expected = vector.Final.Registers;
        var actual = new uint[19];
        machine.DataRegisters.CopyTo(actual, 0);
        machine.AddressRegisters.AsSpan(0, 7).CopyTo(actual.AsSpan(8));
        if ((machine.Status & SupervisorFlag) != 0)
        {
            actual[15] = machine.UserStackPointer;
            actual[16] = machine.AddressRegisters[7];
        }
        else
        {
            actual[15] = machine.AddressRegisters[7];
            actual[16] = machine.UserStackPointer;
        }

        actual[17] = machine.Status;
        actual[18] = (next + 4) & 0xFFFFFF;
        var names = new[] { "D0", "D1", "D2", "D3", "D4", "D5", "D6", "D7", "A0", "A1", "A2", "A3", "A4", "A5", "A6", "USP", "SSP", "SR", "PC" };
        for (var index = 0; index < actual.Length; index++)
        {
            var wanted = expected[index];
            if (index == 18)
            {
                wanted &= 0xFFFFFF;
            }

            if (actual[index] != wanted)
            {
                return $"{names[index]} {actual[index]:X8} != {wanted:X8}";
            }
        }

        foreach (var entry in vector.Final.Ram)
        {
            if (memory.PeekWord(entry.Key) != entry.Value)
            {
                return $"RAM {entry.Key:X6} {memory.PeekWord(entry.Key):X4} != {entry.Value:X4}";
            }
        }

        return null;
    }

    private string Family(InstructionVector vector)
    {
        return vector.Name.Split(' ')[1];
    }
}
