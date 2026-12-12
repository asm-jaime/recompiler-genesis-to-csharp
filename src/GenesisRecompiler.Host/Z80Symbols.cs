using System.Text.RegularExpressions;

namespace GenesisRecompiler.Host;

internal sealed class Z80Symbols
{
    private readonly Dictionary<string, string> symbols = new(StringComparer.OrdinalIgnoreCase);
    private readonly Regex address = new(@"\$[0-9A-F]{4}\b");
    private readonly Regex identifier = new(@"\b[a-zA-Z_][a-zA-Z0-9_]*\b");

    public IEnumerable<string> Definitions()
    {
        return symbols.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key} equ {pair.Value}");
    }

    public bool Define(string line)
    {
        var match = Regex.Match(line, @"^([a-z][a-z0-9_]*)\s+equ\s+(\$[0-9a-f]{1,4})$", RegexOptions.IgnoreCase);
        if (match.Success is false)
        {
            return false;
        }
        if (symbols.TryAdd(match.Groups[1].Value, match.Groups[2].Value) is false)
        {
            throw new InvalidDataException($"Duplicate definition {line}");
        }
        return true;
    }

    public string Resolve(string instruction)
    {
        return identifier.Replace(instruction, match => symbols.GetValueOrDefault(match.Value, match.Value));
    }

    public string Name(string instruction)
    {
        var match = address.Match(instruction);
        if (match.Success is false)
        {
            return instruction;
        }

        var digits = match.Value[1..];
        string? symbol = null;
        if (instruction.StartsWith("call "))
        {
            symbol = $"routine_{digits}";
        }
        else if (instruction.StartsWith("jr ") || instruction.StartsWith("jp ") || instruction.StartsWith("djnz "))
        {
            symbol = $"location_{digits}";
        }
        else if (instruction.Contains($"({match.Value})"))
        {
            symbol = digits switch
            {
                "4000" => "fm_address_1",
                "4001" => "fm_data_1",
                "4002" => "fm_address_2",
                "4003" => "fm_data_2",
                "6000" => "bank_select",
                "7F11" => "psg",
                _ when Convert.ToInt32(digits, 16) < 0x4000 => $"ram_{digits}",
                _ => null
            };
        }

        if (symbol is null)
        {
            return instruction;
        }

        symbols[symbol] = match.Value;
        return instruction.Replace(match.Value, symbol);
    }
}
