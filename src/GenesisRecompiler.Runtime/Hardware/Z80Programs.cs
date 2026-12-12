using System.Security.Cryptography;

namespace GenesisRecompiler.Runtime.Hardware;

[Flags]
public enum Z80Access
{
    None = 0,
    FmAddress = 1,
    FmData = 2,
    Dac = 4,
    Psg = 8,
    BankRead = 16
}

public sealed class Z80Upload(int address, byte[] original)
{
    public int Address { get; } = address;
    public byte[] Original { get; } = original;
    public Dictionary<int, Z80Access> Instructions { get; } = [];
    public string Identity { get; } = $"{address:X4}-{Convert.ToHexString(SHA256.HashData(original))}";
}

public sealed class Z80Programs
{
    private const int RamSize = 8192;
    private readonly Dictionary<string, byte[]> replacements = [];
    private readonly bool[] written = new bool[RamSize];
    private readonly Z80Upload?[] owners = new Z80Upload?[RamSize];
    private readonly Dictionary<string, Z80Upload> executed = [];
    private readonly List<Z80Upload> uploads = [];
    private int first = RamSize;
    private int last;
    private int instruction;
    private Z80Upload? current;
    private Z80Access access;

    public IReadOnlyList<Z80Upload> Executed => uploads;
    public int Changed { get; private set; }
    public int Applied { get; private set; }

    public void Replace(string identity, byte[] assembled)
    {
        replacements[identity] = assembled;
    }

    public int Resets { get; internal set; }

    internal void Written(int address, bool fromSoundProcessor)
    {
        owners[address] = null;
        if (fromSoundProcessor)
        {
            return;
        }

        written[address] = true;
        first = Math.Min(first, address);
        last = Math.Max(last, address);
    }

    internal void BeforeExecution(byte[] ram)
    {
        while (first <= last)
        {
            if (written[first] is false)
            {
                first++;
                continue;
            }

            var start = first;
            while (first <= last && written[first])
            {
                written[first++] = false;
            }

            var upload = new Z80Upload(start, ram[start..first]);
            if (executed.TryGetValue(upload.Identity, out var previous))
            {
                upload = previous;
            }

            if (replacements.TryGetValue(upload.Identity, out var assembled) && assembled.Length == first - start)
            {
                if (assembled.AsSpan().SequenceEqual(upload.Original) is false)
                {
                    Changed++;
                }
                assembled.CopyTo(ram, start);
                Applied++;
            }

            Array.Fill(owners, upload, start, first - start);
        }

        first = RamSize;
        last = 0;
    }

    internal void Begin(ushort address)
    {
        instruction = address & 0x1FFF;
        current = null;
        access = Z80Access.None;
        if (address < RamSize)
        {
            current = owners[instruction];
        }
    }

    internal void Fetch(ushort address, byte value)
    {
        if (current is not null && (address >= RamSize || owners[address] != current || current.Original[address - current.Address] != value))
        {
            current = null;
        }
    }

    internal void Access(Z80Access kind)
    {
        access |= kind;
    }

    internal void End()
    {
        if (current is null)
        {
            return;
        }

        if (current.Instructions.Count == 0)
        {
            executed.Add(current.Identity, current);
            uploads.Add(current);
        }

        current.Instructions[instruction] = current.Instructions.GetValueOrDefault(instruction) | access;
        current = null;
    }
}
