using GenesisRecompiler.Reference;

namespace GenesisRecompiler.Tests.Vectors;

public sealed class VectorBus : IM68000Bus
{
    private readonly byte[] memory = new byte[0x1000000];
    private readonly List<(byte Kind, uint Address, uint Data, uint Upper, uint Lower, uint FunctionCode)> transactions = new(64);
    private readonly List<uint> touched = new(128);

    public bool Recording { get; set; } = true;

    public void Load(VectorState state)
    {
        foreach (var address in touched)
        {
            memory[address] = 0;
            memory[(address + 1) & 0xFFFFFF] = 0;
        }
        touched.Clear();
        transactions.Clear();
        foreach (var entry in state.Ram)
        {
            memory[entry.Key] = (byte)(entry.Value >> 8);
            memory[entry.Key | 1] = (byte)entry.Value;
            touched.Add(entry.Key);
        }
    }

    public void PokeWord(uint address, ushort value)
    {
        memory[address & 0xFFFFFF] = (byte)(value >> 8);
        memory[(address + 1) & 0xFFFFFF] = (byte)value;
        touched.Add(address & 0xFFFFFE);
    }

    public int ResetCount { get; private set; }
    public int AcknowledgedLevel { get; private set; }

    public ushort PeekWord(uint address)
    {
        return (ushort)((memory[address & 0xFFFFFF] << 8) | memory[(address + 1) & 0xFFFFFF]);
    }

    public byte ReadByte(uint address, M68000AccessKind kind, bool supervisor)
    {
        address &= 0xFFFFFF;
        var value = memory[address];
        if ((address & 1) == 0)
        {
            if (Recording)
            {
                transactions.Add((2, address, (uint)value << 8, 1, 0, FunctionCode(kind, supervisor)));
            }
        }
        else
        {
            if (Recording)
            {
                transactions.Add((2, address & 0xFFFFFE, value, 0, 1, FunctionCode(kind, supervisor)));
            }
        }
        return value;
    }

    public ushort ReadWord(uint address, M68000AccessKind kind, bool supervisor)
    {
        address &= 0xFFFFFF;
        var value = PeekWord(address);
        if (Recording)
        {
            transactions.Add((2, address, value, 1, 1, FunctionCode(kind, supervisor)));
        }
        return value;
    }

    public void WriteByte(uint address, byte value, M68000AccessKind kind, bool supervisor)
    {
        address &= 0xFFFFFF;
        memory[address] = value;
        touched.Add(address & 0xFFFFFE);
        if ((address & 1) == 0)
        {
            if (Recording)
            {
                transactions.Add((1, address, (uint)value << 8, 1, 0, FunctionCode(kind, supervisor)));
            }
        }
        else
        {
            if (Recording)
            {
                transactions.Add((1, address & 0xFFFFFE, value, 0, 1, FunctionCode(kind, supervisor)));
            }
        }
    }

    public void WriteWord(uint address, ushort value, M68000AccessKind kind, bool supervisor)
    {
        address &= 0xFFFFFF;
        memory[address] = (byte)(value >> 8);
        memory[(address + 1) & 0xFFFFFF] = (byte)value;
        touched.Add(address);
        if (Recording)
        {
            transactions.Add((1, address, value, 1, 1, FunctionCode(kind, supervisor)));
        }
    }

    public bool Matches(VectorTransaction[] expected)
    {
        var actualIndex = 0;
        foreach (var transaction in expected)
        {
            if (transaction.Kind == 0)
            {
                continue;
            }
            if (actualIndex == transactions.Count || transactions[actualIndex] != (transaction.Kind, transaction.Address, transaction.Data, transaction.Upper, transaction.Lower, transaction.FunctionCode))
            {
                return false;
            }
            actualIndex++;
        }
        return actualIndex == transactions.Count;
    }

    private uint FunctionCode(M68000AccessKind kind, bool supervisor)
    {
        uint function = 1;
        if (kind == M68000AccessKind.InstructionFetch)
        {
            function = 2;
        }
        if (supervisor)
        {
            function |= 4;
        }
        return function;
    }

    public void ResetDevices()
    {
        ResetCount++;
    }

    public void AcknowledgeInterrupt(int level)
    {
        AcknowledgedLevel = level;
    }
}
