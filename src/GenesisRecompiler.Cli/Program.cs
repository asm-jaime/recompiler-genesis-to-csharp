using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using GenesisRecompiler;
using GenesisRecompiler.Cli;
using GenesisRecompiler.Writing;

const string usage = """
    genesis-recompile ROM_FILE OUTPUT_FOLDER [NAME]
      writes a stand-alone C# project. Play with dotnet run -c Release --project OUTPUT_FOLDER -- ROM_FILE
    genesis-recompile analyze ROM_FILE
    genesis-recompile find-readers ROM_FILE FIELD_HEX
    genesis-recompile find-writers ROM_FILE FIELD_HEX
    genesis-recompile inspect-routine ROM_FILE ENTRY_HEX
      read-only JSON queries. Fields use the exact 24-bit start address in analyze, including for record zero.
    genesis-recompile --version
    """;

try
{
    switch (args)
    {
        case ["--version"]:
            Console.WriteLine(Assembly.GetExecutingAssembly().GetName().Version!.ToString(3));
            return 0;
        case ["--help"]:
            Console.WriteLine(usage);
            return 0;
        case ["analyze", var path]:
            Console.WriteLine(new Inspection(File.ReadAllBytes(path)).Analyze());
            return 0;
        case ["find-readers" or "find-writers" or "inspect-routine", var image, var number]:
            if (number.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                number = number[2..];
            }
            if (uint.TryParse(number, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var address) is false
                || address > 0xFFFFFF)
            {
                throw new ArgumentException("Expected a 24-bit hexadecimal address");
            }
            var inspection = new Inspection(File.ReadAllBytes(image));
            Console.WriteLine(args[0] switch
            {
                "find-readers" => inspection.Readers(address),
                "find-writers" => inspection.Writers(address),
                _ => inspection.Routine(address)
            });
            return 0;
        case ["find-readers" or "find-writers" or "inspect-routine" or "analyze", ..]:
        case { Length: < 2 or > 3 }:
            Console.Error.WriteLine(usage);
            return 2;
    }

    var clock = Stopwatch.StartNew();
    string? name = null;
    if (args.Length == 3)
    {
        name = args[2];
    }

    var rom = File.ReadAllBytes(args[0]);
    var pipeline = new GenesisPipeline();
    var project = new ProjectWriter(pipeline).Write(rom, args[1], name, new EmbeddedSources().Read());
    Console.WriteLine($"{project.Title}: {project.Routines} routines, {project.Files.Count} files, {project.ProjectFile} ({clock.Elapsed.TotalSeconds:F1} s)");
    Console.WriteLine($"{project.DataGroups} data groups, {project.GroupedRoutines} grouped routines including {project.SharedRoutines} shared");
    Console.WriteLine($"play: dotnet run -c Release --project \"{args[1]}\" -- \"{Path.GetFullPath(args[0])}\"");
    return 0;
}
catch (Exception failure) when (failure is ArgumentException or IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(failure.Message);
    return 2;
}
