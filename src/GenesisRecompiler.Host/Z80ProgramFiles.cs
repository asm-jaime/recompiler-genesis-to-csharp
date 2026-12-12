using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using GenesisRecompiler.Runtime.Hardware;

namespace GenesisRecompiler.Host;

public sealed class Z80ProgramFiles(string folder, string romSha1)
{
    private sealed record Entry(string Name, string Identity, int Start, int Size);
    private readonly string directory = Path.Combine(folder, "z80");
    private readonly string index = Path.Combine(folder, "z80", "programs.txt");
    private readonly Z80Decoder decoder = new();
    public List<string> Refusals { get; } = [];

    public string Write(Z80Programs programs)
    {
        var entries = Entries().ToDictionary(entry => entry.Identity);
        var added = 0;
        var next = 1;
        foreach (var upload in programs.Executed)
        {
            Directory.CreateDirectory(directory);
            if (entries.TryGetValue(upload.Identity, out var entry) is false)
            {
                string name;
                do
                {
                    name = $"program-{next++:D3}.asm.txt";
                }
                while (File.Exists(Path.Combine(directory, name)) || entries.Values.Any(existing => existing.Name == name));

                entry = new Entry(name, upload.Identity, upload.Address, upload.Original.Length);
                entries.Add(upload.Identity, entry);
                File.AppendAllText(index, $"{name} rom={romSha1} upload={entry.Identity} bytes={entry.Size}\n");
            }

            var path = Path.Combine(directory, entry.Name);
            if (File.Exists(path) is false)
            {
                File.WriteAllText(path, Listing(upload));
                added++;
            }
        }

        return $"Z80 resets {programs.Resets}, executed uploads {programs.Executed.Count}, {added} new listings in {directory}";
    }

    public Z80Programs Load()
    {
        Refusals.Clear();
        var programs = new Z80Programs();
        foreach (var entry in Entries())
        {
            var path = Path.Combine(directory, entry.Name);
            if (File.Exists(path) is false)
            {
                continue;
            }

            try
            {
                programs.Replace(entry.Identity, Assemble(path, entry));
            }
            catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                Refusals.Add($"Ignoring {path}: {error.Message}");
            }
        }
        return programs;
    }

    private byte[] Assemble(string path, Entry entry)
    {
        var bytes = new List<byte>();
        var symbols = new Z80Symbols();
        var lineNumber = 0;
        foreach (var source in File.ReadLines(path))
        {
            lineNumber++;
            var line = source.Split(';')[0].Trim();
            if (line.Length == 0 || symbols.Define(line))
            {
                continue;
            }

            var address = entry.Start + bytes.Count;
            if (line.Length < 6 || char.IsWhiteSpace(line[4]) is false
                || line[..4].Equals($"{address:X4}", StringComparison.OrdinalIgnoreCase) is false)
            {
                throw new InvalidDataException($"Line {lineNumber} expected address {address:X4}");
            }

            var instruction = line[4..].Trim();
            if (instruction.StartsWith("db ", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var digit in instruction[3..].Split(',', StringSplitOptions.TrimEntries))
                {
                    if (digit.Length != 3 || digit[0] != '$'
                        || byte.TryParse(digit.AsSpan(1), NumberStyles.HexNumber, null, out var value) is false)
                    {
                        throw new InvalidDataException($"Invalid db byte on line {lineNumber}");
                    }
                    bytes.Add(value);
                }
            }
            else
            {
                bytes.AddRange(decoder.Assemble(symbols.Resolve(instruction), address));
            }
        }

        if (bytes.Count != entry.Size)
        {
            throw new InvalidDataException($"Expected {entry.Size} bytes, assembled {bytes.Count}");
        }

        return bytes.ToArray();
    }

    private IEnumerable<Entry> Entries()
    {
        if (File.Exists(index) is false)
        {
            yield break;
        }

        var identities = new HashSet<string>();
        var names = new HashSet<string>();
        foreach (var line in File.ReadLines(index))
        {
            var match = Regex.Match(line, @"^(program-[0-9]+\.asm\.txt) rom=(\S+) upload=(([0-9A-F]{4})-[0-9A-F]{64}) bytes=([0-9]+)$");
            var fields = match.Groups;
            if (match.Success is false || fields[2].Value != romSha1
                || int.TryParse(fields[5].Value, out var size) is false || size is < 1 or > 8192
                || int.TryParse(fields[4].Value, NumberStyles.HexNumber, null, out var start) is false || start + size > 8192
                || names.Add(fields[1].Value) is false || identities.Add(fields[3].Value) is false)
            {
                Refusals.Add($"Ignoring invalid, duplicate or foreign Z80 entry in {index}: {line}");
                continue;
            }

            yield return new Entry(fields[1].Value, fields[3].Value, start, size);
        }
    }

    private string Listing(Z80Upload upload)
    {
        var symbols = new Z80Symbols();
        var result = new StringBuilder();
        var bytes = upload.Original;
        var offset = 0;
        while (offset < bytes.Length)
        {
            var address = upload.Address + offset;
            result.Append($"{address:X4}  ");
            if (upload.Instructions.TryGetValue(address, out var access)
                && decoder.Decode(bytes.AsSpan(offset), address) is { } instruction
                && Enumerable.Range(address + 1, instruction.Length - 1).Any(upload.Instructions.ContainsKey) is false)
            {
                result.Append(symbols.Name(instruction.Text));
                if (access != Z80Access.None)
                {
                    result.Append($"  ; {access}");
                }
                if (upload.FirstMainWritesRead.TryGetValue(address, out var ram))
                {
                    result.Append($"  ; first read of separate 68000 write at ${ram:X4}");
                }
                if (upload.FirstBankReads.TryGetValue(address, out var bank))
                {
                    result.Append($"  ; first bank read at ${bank:X6}");
                }
                result.AppendLine();
                offset += instruction.Length;
                continue;
            }

            var start = offset++;
            while (offset < bytes.Length && offset - start < 16 && upload.Instructions.ContainsKey(upload.Address + offset) is false)
            {
                offset++;
            }
            result.AppendLine("db " + string.Join(",", bytes[start..offset].Select(value => $"${value:X2}")));
        }
        var header = new StringBuilder();
        header.AppendLine("; Z80 RAM address and instruction. Preserve addresses. db holds bytes without a proven instruction.");
        foreach (var definition in symbols.Definitions())
        {
            header.AppendLine(definition);
        }
        return header.AppendLine().Append(result).ToString();
    }
}
