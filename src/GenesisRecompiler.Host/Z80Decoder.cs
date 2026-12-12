using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace GenesisRecompiler.Host;

public sealed record Z80Instruction(string Text, int Length);

public sealed partial class Z80Decoder
{
    private sealed record Encoding(string Pattern, byte[] Opcode);
    private readonly Dictionary<string, Encoding> encodings = [];
    private readonly Dictionary<(int Prefix, int Opcode), Encoding> instructions = [];
    private readonly Regex number = new(@"[+-]?\$[0-9a-f]+");

    public Z80Decoder()
    {
        for (var opcode = 0; opcode < 256; opcode++)
        {
            Add(0, opcode, Base(opcode, "hl"));
            Add(0xCB, opcode, Bit(opcode, null));
            foreach (var prefix in new[] { 0xDD, 0xFD })
            {
                var pointer = prefix switch { 0xDD => "ix", _ => "iy" };
                var indexed = Base(opcode, pointer);
                if (indexed != Base(opcode, "hl"))
                {
                    Add(prefix, opcode, indexed);
                }
                Add(prefix << 8 | 0xCB, opcode, Bit(opcode, pointer));
            }
        }

        for (var opcode = 0; opcode < 256; opcode++)
        {
            Add(0xED, opcode, Extended(opcode));
        }
    }

    private void Add(int prefix, int opcode, string pattern)
    {
        if (pattern.Length == 0)
        {
            return;
        }

        byte[] bytes = prefix switch
        {
            0 => [(byte)opcode],
            > 255 => [(byte)(prefix >> 8), (byte)prefix, (byte)opcode],
            _ => [(byte)prefix, (byte)opcode]
        };
        if (encodings.ContainsKey(Key(pattern)))
        {
            pattern = $"ed{opcode:x2} " + pattern;
        }
        var encoding = new Encoding(pattern, bytes);
        instructions.Add((prefix, opcode), encoding);
        encodings.Add(Key(pattern), encoding);
    }

    private string Key(string pattern)
    {
        return pattern.Replace(" ", "").Replace('@', '#').Replace('^', '#').Replace('~', '#');
    }

    public Z80Instruction? Decode(ReadOnlySpan<byte> source, int address)
    {
        var cursor = 0;
        while (cursor < source.Length && source[cursor] is 0xDD or 0xFD)
        {
            cursor++;
        }
        if (cursor == source.Length)
        {
            return null;
        }

        var ignored = cursor;
        var prefix = 0;
        var opcode = source[cursor++];
        var displacement = 0;
        if (opcode is 0xCB or 0xED)
        {
            prefix = opcode;
            if (opcode == 0xCB && ignored > 0)
            {
                prefix |= source[--ignored] << 8;
                if (cursor == source.Length)
                {
                    return null;
                }
                displacement = (sbyte)source[cursor++];
            }
            if (cursor == source.Length)
            {
                return null;
            }
            opcode = source[cursor++];
        }
        else if (ignored > 0 && instructions.ContainsKey((source[ignored - 1], opcode)))
        {
            prefix = source[--ignored];
        }

        var pattern = instructions[(prefix, opcode)].Pattern;
        if (pattern.Contains('^'))
        {
            if (prefix <= 255)
            {
                if (cursor == source.Length)
                {
                    return null;
                }
                displacement = (sbyte)source[cursor++];
            }
            var sign = displacement switch { < 0 => "-", _ => "+" };
            pattern = pattern.Replace("^", $"{sign}${Math.Abs(displacement):X2}");
        }

        if (pattern.Contains('@'))
        {
            if (cursor + 2 > source.Length)
            {
                return null;
            }
            pattern = pattern.Replace("@", $"${source[cursor + 1]:X2}{source[cursor]:X2}");
            cursor += 2;
        }
        else if (pattern.Contains('#') || pattern.Contains('~'))
        {
            if (cursor == source.Length)
            {
                return null;
            }
            var operand = source[cursor++];
            pattern = pattern.Replace("#", $"${operand:X2}").Replace("~", $"${(ushort)(address + cursor + (sbyte)operand):X4}");
        }

        if (ignored > 0)
        {
            var extra = new StringBuilder();
            foreach (var value in source[..ignored])
            {
                extra.Append($"{value:x2} ");
            }
            pattern = extra.Append(pattern).ToString();
        }
        return new Z80Instruction(pattern, cursor);
    }

    public byte[] Assemble(string text, int address)
    {
        var bytes = new List<byte>();
        var line = text.ToLowerInvariant().Trim();
        while (line.StartsWith("dd ") || line.StartsWith("fd "))
        {
            bytes.Add(Convert.ToByte(line[..2], 16));
            line = line[3..].TrimStart();
        }

        if (line.Contains('#'))
        {
            throw new InvalidDataException("Expected hexadecimal operand");
        }

        var numbers = new Queue<int>();
        var key = number.Replace(line.Replace(" ", "").Replace("\t", ""), match =>
        {
            var digits = match.Value.AsSpan(match.Value.IndexOf('$') + 1);
            if (ushort.TryParse(digits, NumberStyles.HexNumber, null, out var value) is false)
            {
                throw new InvalidDataException($"Invalid number {match.Value}");
            }

            numbers.Enqueue(match.Value[0] switch { '-' => -value, _ => value });
            return "#";
        });
        if (encodings.TryGetValue(key, out var encoding) is false)
        {
            throw new InvalidDataException($"Unknown Z80 instruction {text}");
        }

        bytes.AddRange(encoding.Opcode);
        if (encoding.Pattern.Contains('^'))
        {
            var displacement = Signed(numbers.Dequeue());
            if (encoding.Opcode.Length == 3)
            {
                bytes.Insert(bytes.Count - 1, displacement);
            }
            else
            {
                bytes.Add(displacement);
            }
        }
        if (numbers.TryDequeue(out var operand))
        {
            if (operand < 0)
            {
                throw new InvalidDataException("Negative operand");
            }
            if (encoding.Pattern.Contains('~'))
            {
                bytes.Add(Signed((short)(operand - address - bytes.Count - 1)));
            }
            else if (encoding.Pattern.Contains('@'))
            {
                bytes.Add((byte)operand);
                bytes.Add((byte)(operand >> 8));
            }
            else if (operand <= 255)
            {
                bytes.Add((byte)operand);
            }
            else
            {
                throw new InvalidDataException("Byte out of range");
            }
        }

        return bytes.ToArray();
    }

    private byte Signed(int value)
    {
        if (value is < -128 or > 127)
        {
            throw new InvalidDataException("Displacement out of range");
        }
        return (byte)value;
    }
}
