using System.Reflection;
using GenesisRecompiler.Reference;
using GenesisRecompiler.Runtime;
using GenesisRecompiler.Tests.Vectors;
using GenesisRecompiler.Writing;

namespace GenesisRecompiler.Tests.Programs;

public sealed record ProgramOutcome(string? Difference, uint[] Registers);

public sealed class ProgramComparison(GenesisPipeline? pipeline = null)
{
    private const uint Sentinel = 0x000100;
    private const uint StackTop = 0xFFFE00;
    private const ushort SupervisorStatus = 0x2700;
    private const int MaximumSteps = 100000;
    private const uint RamStart = 0xFF0000;
    private const uint RamEnd = 0x1000000;
    private const int RegisterCount = 18;

    private readonly string[] names = ["D0", "D1", "D2", "D3", "D4", "D5", "D6", "D7", "A0", "A1", "A2", "A3", "A4", "A5", "A6", "USP", "SP", "SR"];

    public ProgramOutcome Run(byte[] rom)
    {
        var expected = Reference(rom, Entry(rom));
        var memory = new ProgramRuntimeMemory(rom);
        var actual = Recompiled(rom, memory);
        for (var index = 0; index < RegisterCount; index++)
        {
            if (actual[index] != expected.Registers[index])
            {
                return new ProgramOutcome($"{names[index]} {actual[index]:X8} != {expected.Registers[index]:X8}", actual);
            }
        }

        for (var address = RamStart; address < RamEnd; address += 2)
        {
            if (memory.PeekWord(address) != expected.Bus.PeekWord(address))
            {
                return new ProgramOutcome($"RAM {address:X6} {memory.PeekWord(address):X4} != {expected.Bus.PeekWord(address):X4}", actual);
            }
        }

        return new ProgramOutcome(null, actual);
    }

    private (uint[] Registers, VectorBus Bus) Reference(byte[] rom, uint entry)
    {
        var bus = new VectorBus { Recording = false };
        for (var address = 0u; address + 1 < rom.Length; address += 2)
        {
            bus.PokeWord(address, (ushort)((rom[address] << 8) | rom[address + 1]));
        }

        bus.PokeWord(StackTop - 4, (ushort)(Sentinel >> 16));
        bus.PokeWord(StackTop - 2, (ushort)Sentinel);
        var registers = new uint[19];
        registers[16] = StackTop - 4;
        registers[17] = SupervisorStatus;
        registers[18] = entry + 4;
        var processor = new M68000Processor(bus);
        processor.Load(registers, [bus.PeekWord(entry), bus.PeekWord(entry + 2)]);
        for (var step = 0; step < MaximumSteps && processor.ProgramCounter != Sentinel; step++)
        {
            processor.Step();
        }

        if (processor.ProgramCounter != Sentinel)
        {
            throw new InvalidOperationException($"The reference did not return to {Sentinel:X6}");
        }

        return (processor.Snapshot(), bus);
    }

    public uint[] Recompiled(byte[] rom)
    {
        return Recompiled(rom, new ProgramRuntimeMemory(rom));
    }

    private uint Entry(byte[] rom)
    {
        return (uint)((rom[4] << 24) | (rom[5] << 16) | (rom[6] << 8) | rom[7]);
    }

    private uint[] Recompiled(byte[] rom, ProgramRuntimeMemory memory)
    {
        var entry = Entry(rom);
        var source = new RoutineSourceWriter().Write((pipeline ?? new GenesisPipeline()).Compile(rom), "RecompiledProgram");
        var program = new InMemoryCompiler().Compile(source).GetType("RecompiledProgram")!;
        var machine = new RecompiledMachine(memory) { Status = SupervisorStatus };
        machine.AddressRegisters[7] = StackTop;
        machine.PushLong(Sentinel);
        var instance = Activator.CreateInstance(program, machine);
        try
        {
            program.GetMethod("Run")!.Invoke(instance, [entry, Sentinel]);
        }
        catch (TargetInvocationException failure)
        {
            throw failure.InnerException!;
        }

        machine.RequireReturn(Sentinel);
        var registers = new uint[RegisterCount];
        machine.DataRegisters.CopyTo(registers, 0);
        machine.AddressRegisters.AsSpan(0, 7).CopyTo(registers.AsSpan(8));
        registers[15] = machine.UserStackPointer;
        registers[16] = machine.AddressRegisters[7];
        registers[17] = machine.Status;
        return registers;
    }
}
