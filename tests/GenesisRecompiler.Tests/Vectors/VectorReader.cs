using System.Text;

namespace GenesisRecompiler.Tests.Vectors;

public sealed record VectorState(uint[] Registers, ushort[] Prefetch, KeyValuePair<uint, ushort>[] Ram);
public sealed record VectorTransaction(byte Kind, uint Cycles, uint FunctionCode, uint Address, uint Data, uint Upper, uint Lower);
public sealed record InstructionVector(string Name, VectorState Initial, VectorState Final, uint Cycles, VectorTransaction[] Transactions);

public sealed class VectorReader
{
    public IEnumerable<InstructionVector> Read(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream, Encoding.UTF8);
        Require(reader.ReadUInt32(), 0x1A3F5D71);
        var count = reader.ReadUInt32();
        if (count == 0)
        {
            throw new InvalidDataException(path);
        }
        for (var index = 0; index < count; index++)
        {
            Header(reader, 0xABC12367);
            Header(reader, 0x89ABCDEF);
            var name = Encoding.UTF8.GetString(reader.ReadBytes((int)reader.ReadUInt32()));
            var initial = ReadState(reader);
            var final = ReadState(reader);
            Header(reader, 0x456789AB);
            var cycles = reader.ReadUInt32();
            var transactions = new VectorTransaction[reader.ReadUInt32()];
            for (var transactionIndex = 0; transactionIndex < transactions.Length; transactionIndex++)
            {
                var kind = reader.ReadByte();
                var duration = reader.ReadUInt32();
                if (kind == 0)
                {
                    transactions[transactionIndex] = new(kind, duration, 0, 0, 0, 0, 0);
                }
                else
                {
                    transactions[transactionIndex] = new(kind, duration, reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32());
                }
            }
            yield return new(name, initial, final, cycles, transactions);
        }
        if (stream.Position != stream.Length)
        {
            throw new InvalidDataException(path);
        }
    }

    private VectorState ReadState(BinaryReader reader)
    {
        Header(reader, 0x01234567);
        var registers = new uint[19];
        for (var index = 0; index < registers.Length; index++)
        {
            registers[index] = reader.ReadUInt32();
        }
        var prefetch = new[] { (ushort)reader.ReadUInt32(), (ushort)reader.ReadUInt32() };
        var ram = new KeyValuePair<uint, ushort>[reader.ReadUInt32()];
        for (var index = 0; index < ram.Length; index++)
        {
            ram[index] = new(reader.ReadUInt32(), reader.ReadUInt16());
        }
        return new(registers, prefetch, ram);
    }

    private void Header(BinaryReader reader, uint magic)
    {
        reader.ReadUInt32();
        Require(reader.ReadUInt32(), magic);
    }

    private void Require(uint actual, uint expected)
    {
        if (actual != expected)
        {
            throw new InvalidDataException($"{actual:X8} != {expected:X8}");
        }
    }
}
