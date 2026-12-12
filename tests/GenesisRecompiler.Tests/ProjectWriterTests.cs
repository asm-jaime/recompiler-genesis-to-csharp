using FluentAssertions;
using GenesisRecompiler.Writing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace GenesisRecompiler.Tests;

public sealed class ProjectWriterTests
{
    [Test]
    public void project_writer_should_write_a_project_whose_sources_compile()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x00, 0x00FFFE00)
            .Long(0x04, 0x00000200)
            .Long(0x78, 0x00000300)
            .Words(0x150, 0x5445, 0x5354, 0x2047, 0x414D, 0x4520, 0x2020)
            .Words(0x200, 0x33FC, 0x8164, 0x00C0, 0x0004, 0x46FC, 0x2000, 0x60FE)
            .Words(0x300, 0x52B9, 0x00FF, 0x0000, 0x4E73);
        var outputFolder = Directory.CreateTempSubdirectory("genesis-project-").FullName;

        // Act
        var project = new ProjectWriter().Write(rom.Bytes, outputFolder, null, new SupportSources().Read());

        // Assert
        project.Name.Should().Be("TestGame");
        project.Title.Should().Be("TEST GAME");
        File.ReadAllText(project.ProjectFile).Should().Contain("<OutputType>Exe</OutputType>");
        var trees = Directory.EnumerateFiles(outputFolder, "*.cs", SearchOption.AllDirectories)
            .Select(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file), new CSharpParseOptions(LanguageVersion.Preview), file));
        var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create(project.Name, trees, platform,
            new CSharpCompilationOptions(OutputKind.ConsoleApplication, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Enable));
        using var stream = new MemoryStream();
        var errors = compilation.Emit(stream).Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Take(10);
        errors.Should().BeEmpty();
        Directory.Delete(outputFolder, true);
    }

    [Test]
    public void project_writer_should_write_play_and_release_commands_for_the_game()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x00, 0x00FFFE00)
            .Long(0x04, 0x00000200)
            .Words(0x150, 0x5445, 0x5354, 0x2047, 0x414D, 0x4520, 0x2020)
            .Words(0x200, 0x60FE);
        var outputFolder = Directory.CreateTempSubdirectory("genesis-project-").FullName;

        // Act
        var project = new ProjectWriter().Write(rom.Bytes, outputFolder, null, new Dictionary<string, string>());

        // Assert
        project.Files.Should().Contain(["command.play.sh", "command.play.ps1", "command.release.sh"]);
        File.ReadAllText(Path.Combine(outputFolder, "command.play.sh")).Should().Contain("--project TestGame.csproj");
        File.ReadAllText(Path.Combine(outputFolder, "command.release.sh")).Should().Contain("TestGame.exe");
        Directory.Delete(outputFolder, true);
    }

    [Test]
    public void project_writer_should_write_a_project_without_the_sound_chip_protocol()
    {
        // Arrange
        var rom = new Programs.VideoPortProgram().Words(0x13FC, 0x009F, 0x00C0, 0x0011).Build();
        var folder = Directory.CreateTempSubdirectory().FullName;

        // Act
        var project = new ProjectWriter().Write(rom, folder, null, new SupportSources().Read());

        // Assert
        var files = project.Files.Select(Path.GetFileName);
        files.Should().Contain(["SoundPortAdapter.cs", "SoundScene.cs"]).And.NotContain(["GenesisYm2612.cs", "GenesisPsg.cs"]);
        File.ReadAllText(Path.Combine(folder, "Recompiled", "RecompiledProgram.cs")).Should().Contain("machine.WritePsg(");
        Directory.Delete(folder, true);
    }

    [Test]
    public void project_writer_should_write_a_project_without_the_video_chip()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x00, 0x00FFFE00)
            .Long(0x04, 0x00000200)
            .Words(0x150, 0x5445, 0x5354, 0x2047, 0x414D, 0x4520, 0x2020)
            .Words(0x200, 0x60FE);
        var outputFolder = Directory.CreateTempSubdirectory("genesis-project-").FullName;

        // Act
        new ProjectWriter().Write(rom.Bytes, outputFolder, null, new SupportSources().Read());

        // Assert
        var roots = Directory.EnumerateFiles(outputFolder, "*.cs", SearchOption.AllDirectories)
            .Select(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot())
            .ToList();
        var types = roots.SelectMany(root => root.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.BaseTypeDeclarationSyntax>())
            .Select(declaration => declaration.Identifier.Text)
            .ToList();
        var members = roots.SelectMany(root => root.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MemberDeclarationSyntax>())
            .SelectMany(member => member.ChildTokens().Where(token => token.IsKind(SyntaxKind.IdentifierToken)))
            .Select(token => token.Text)
            .ToList();
        types.Should().Contain(["VideoPortAdapter", "VideoScene", "SceneRenderer", "IRecompiledVideo"])
            .And.NotContain(["GenesisVdp", "IVideoTiming"]);
        members.Should().Contain(["SetRegister", "SetAddress", "WriteData"])
            .And.NotContain(["VideoTiming", "Z80WaitingForDma", "WaitForProcessor", "WriteMode4Vram"]);
        Directory.Delete(outputFolder, true);
    }
}
