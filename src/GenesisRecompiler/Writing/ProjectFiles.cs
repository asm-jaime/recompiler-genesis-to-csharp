using System.Security.Cryptography;
using System.Text;

namespace GenesisRecompiler.Writing;

internal sealed class ProjectFiles
{
    public const string ProgramClass = "RecompiledProgram";
    private const int OverseasTitle = 0x150;
    private const int DomesticTitle = 0x120;
    private const int TitleLength = 48;

    public WrittenProject Write(byte[] rom, string outputFolder, string? name, IReadOnlyDictionary<string, string> supportFiles,
        IReadOnlyDictionary<string, string> sources, int routineCount)
    {
        var title = Title(rom);
        var projectName = name ?? ProjectName(title);
        var files = new Dictionary<string, string>
        {
            [$"{projectName}.csproj"] = ProjectFile(sources.Keys),
            ["Program.cs"] = ProgramFile(title, Convert.ToHexStringLower(SHA1.HashData(rom))),
            ["Usings.cs"] = UsingsFile(),
            ["Directory.Build.props"] = "<Project>\n</Project>\n",
            [".gitignore"] = "bin/\nobj/\nartifacts/\n*.bin\n*.sram\ncrash.txt\ninput.settings\ncommand.release.settings\nresources/\n",
        };
        foreach (var (path, content) in sources)
        {
            files[$"Recompiled/{path}"] = content;
        }

        foreach (var (path, content) in new ProjectCommands(projectName, title).Files())
        {
            files[path] = content;
        }

        foreach (var (path, content) in supportFiles)
        {
            files[path] = content;
        }

        foreach (var (path, content) in files)
        {
            var fullPath = Path.Combine(outputFolder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.WriteAllText(fullPath, content);
            if (OperatingSystem.IsWindows() || fullPath.EndsWith(".sh") is false)
            {
                continue;
            }

            File.SetUnixFileMode(fullPath, File.GetUnixFileMode(fullPath) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
        }

        return new WrittenProject(Path.Combine(outputFolder, $"{projectName}.csproj"), projectName, title, routineCount, files.Keys.Order().ToList());
    }

    private string Title(byte[] rom)
    {
        foreach (var offset in new[] { OverseasTitle, DomesticTitle })
        {
            if (rom.Length < offset + TitleLength)
            {
                continue;
            }

            var text = Encoding.ASCII.GetString(rom, offset, TitleLength);
            var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(word => word.All(character => character >= 0x20 && character < 0x7F));
            var title = string.Join(' ', words);
            if (title.Length > 0)
            {
                return title;
            }
        }

        return "Recompiled Game";
    }

    private string ProjectName(string title)
    {
        var builder = new StringBuilder();
        foreach (var word in title.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var letters = new string(word.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
            if (letters.Length > 0)
            {
                builder.Append(char.ToUpperInvariant(letters[0])).Append(letters[1..]);
            }
        }

        if (builder.Length == 0 || char.IsDigit(builder[0]))
        {
            builder.Insert(0, "Game");
        }

        return builder.ToString();
    }

    private string ProjectFile(IEnumerable<string> sources)
    {
        var generated = sources.Where(path => path.Contains('/')).Order(StringComparer.Ordinal)
            .Select(path => $"<Compile Include=\"Recompiled/{path}\" />");
        return $$"""
            <Project Sdk="Microsoft.NET.Sdk">

              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net10.0</TargetFramework>
                <ImplicitUsings>disable</ImplicitUsings>
                <Nullable>enable</Nullable>
                <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
                <NoWarn>CS0162;CS0164;CS1522;CS8321</NoWarn>
                <ServerGarbageCollection>false</ServerGarbageCollection>
                <ConcurrentGarbageCollection>true</ConcurrentGarbageCollection>
              </PropertyGroup>

              <ItemGroup>
                <Compile Remove="Recompiled/Data/*.cs;Recompiled/Behaviour/*.cs" />
                {{string.Join("\n    ", generated)}}
              </ItemGroup>

            </Project>

            """;
    }

    private string UsingsFile()
    {
        return """
            global using System;
            global using System.Collections.Generic;
            global using System.IO;
            global using System.Linq;
            global using System.Threading;
            global using System.Threading.Tasks;

            """;
    }

    private string ProgramFile(string title, string sha1)
    {
        var escapedTitle = title.Replace("\\", "\\\\").Replace("\"", "\\\"");
        return $$"""
            return new GenesisRecompiler.Host.GameHost("{{escapedTitle}}", "{{sha1}}", machine => new {{ProgramClass}}(machine)).Main(args);

            """;
    }
}
