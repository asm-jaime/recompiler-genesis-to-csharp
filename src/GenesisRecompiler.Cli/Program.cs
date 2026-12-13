using System.Diagnostics;
using GenesisRecompiler;
using GenesisRecompiler.Cli;
using GenesisRecompiler.Writing;

if (args.Length is < 2 or > 3)
{
    Console.Error.WriteLine("""
        genesis-recompile ROM_FILE OUTPUT_FOLDER [NAME]
          writes a stand-alone C# project that plays the game; run it with: dotnet run --project OUTPUT_FOLDER -- ROM_FILE
        """);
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
