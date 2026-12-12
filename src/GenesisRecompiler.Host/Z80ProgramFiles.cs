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
        var result = new StringBuilder();
        result.AppendLine("; Z80 RAM address and instruction. Preserve addresses. db holds bytes without a proven instruction.");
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
                result.Append(instruction.Text);
                if (access != Z80Access.None)
                {
                    result.Append($"  ; {access}");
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
        return result.ToString();
    }
}
