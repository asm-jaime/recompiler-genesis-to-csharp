using GenesisRecompiler.Discovery;
using GenesisRecompiler.Host;
using GenesisRecompiler.Runtime;
using GenesisRecompiler.Writing;
using EmulatorButtons = GenesisRecompiler.Comparator.Emulator.GenesisButtons;
using EmulatorConsole = GenesisRecompiler.Comparator.Emulator.GenesisConsole;

namespace GenesisRecompiler.Comparator;

public sealed class GameComparison
{
    private readonly SideBySide pictures = new();
    private readonly List<string> emulatorSound = [];
    private ButtonScript script = null!;
    private EmulatorConsole emulator = null!;
    private RuntimeRun recompiled = null!;
    private RuntimeRun interpreted = null!;
    private FrameExchange exchange = null!;
    private StreamWriter report = null!;
    private string outputFolder = "";
    private int shots;
    private long framesCompared;
    private string? interpreterDifference;
    private string? emulatorFailure;
    private string? stopReason;
    private int emulatorPictureFrames;
    private long? firstEmulatorPicture;
    private int emulatorRamFrames;
    private long? firstEmulatorRam;
    private int emulatorSoundFrames;
    private long? firstEmulatorSound;

    public int Run(byte[] rom, IEnumerable<string> scriptLines, string folder)
    {
        outputFolder = folder;
        Directory.CreateDirectory(outputFolder);
        script = new ButtonScript(scriptLines);
        var source = new RoutineWriter().Write(new RoutineDiscovery().Discover(rom), "RecompiledProgram");
        var program = new InMemoryCompiler().Compile(source).GetType("RecompiledProgram")!;
        emulator = new EmulatorConsole(rom, null, true);
        emulator.Renderer!.PlayMode = true;
        emulator.Bus.PortWritten = write => emulatorSound.Add($"{write.Device} {write.Address:X6}={write.Value:X2}");
        exchange = new FrameExchange(2, FrameCompleted);
        recompiled = new RuntimeRun("recompiled", rom, machine => (IRecompiledProgram)Activator.CreateInstance(program, machine)!, exchange);
        interpreted = new RuntimeRun("interpreted", rom, machine => new InterpretedProgram(machine), exchange);
        using (report = new StreamWriter(Path.Combine(outputFolder, "report.txt")))
        {
            report.WriteLine("recompiled: the recompiled C#; interpreted: the reference interpreter in the same GenesisConsole (must be equal);");
            report.WriteLine("emulator: the ROM on an independent emulator with real 68000 timing (differences are reported, not failed)");
            report.WriteLine("pictures: recompiled, emulator, red where they differ");
            report.WriteLine();
            recompiled.Start();
            interpreted.Start();
            recompiled.Join();
            interpreted.Join();
            var summary = Summary();
            report.WriteLine();
            report.WriteLine(summary);
            Console.WriteLine(summary);
        }

        Console.WriteLine($"report and {shots} pictures in {Path.GetFullPath(outputFolder)}");
        if (interpreterDifference is not null || recompiled.Failure is not null || interpreted.Failure is not null)
        {
            return 1;
        }

        return 0;
    }

    private void FrameCompleted()
    {
        try
        {
            CompareFrame();
        }
        catch (Exception failure)
        {
            stopReason = $"comparator failed: {failure.Message}";
            exchange.Stopping = true;
        }
    }

    private void CompareFrame()
    {
        var mine = recompiled.Latest;
        var reference = interpreted.Latest;
        if (recompiled.Failure is not null || interpreted.Failure is not null || mine is null || reference is null || mine.Frame != reference.Frame)
        {
            exchange.Stopping = true;
            return;
        }

        var frame = mine.Frame;
        framesCompared = frame;
        var difference = mine.Difference(reference);
        if (difference is not null)
        {
            interpreterDifference = $"frame {frame}: {difference}";
            report.WriteLine($"frame {frame}: recompiled differs from interpreted: {difference}");
            pictures.Write(mine.Rgb, mine.Width, reference.Rgb, reference.Width, Path.Combine(outputFolder, $"{shots++:D3}-interpreter-difference-f{frame}.png"));
            exchange.Stopping = true;
            return;
        }

        CompareWithEmulator(mine);
        var step = script.Advance(frame);
        foreach (var name in step.Shots)
        {
            Shoot(mine, name);
        }

        if (step.Finished)
        {
            Shoot(mine, "end");
            exchange.Stopping = true;
            return;
        }

        exchange.Held = step.Held;
    }

    private void CompareWithEmulator(ConsoleState mine)
    {
        if (emulatorFailure is not null)
        {
            return;
        }

        try
        {
            emulator.RunFrame((EmulatorButtons)(byte)exchange.Held);
        }
        catch (Exception failure)
        {
            emulatorFailure = $"emulator stopped at frame {mine.Frame}: {failure.GetType().Name}: {failure.Message}";
            report.WriteLine(emulatorFailure);
            return;
        }

        var renderer = emulator.Renderer!;
        var pixels = pictures.DifferingPixels(mine.Rgb, mine.Width, renderer.Rgb, renderer.Width);
        var ram = Enumerable.Range(0, mine.Ram.Length).Count(index => mine.Ram[index] != emulator.Bus.Ram[index]);
        var soundEqual = mine.SoundWrites.SequenceEqual(emulatorSound);
        var soundCount = emulatorSound.Count;
        emulatorSound.Clear();
        if (pixels == 0 && ram == 0 && soundEqual)
        {
            return;
        }

        if (pixels > 0)
        {
            emulatorPictureFrames++;
            if (firstEmulatorPicture is null)
            {
                firstEmulatorPicture = mine.Frame;
                Shoot(mine, "first-emulator-picture-difference");
            }
        }

        if (ram > 0)
        {
            emulatorRamFrames++;
            firstEmulatorRam ??= mine.Frame;
        }

        var sound = "sound same";
        if (soundEqual is false)
        {
            emulatorSoundFrames++;
            firstEmulatorSound ??= mine.Frame;
            sound = $"sound differs ({mine.SoundWrites.Count} writes / {soundCount})";
        }

        report.WriteLine($"frame {mine.Frame}: emulator picture {pixels} pixels differ; RAM {ram} bytes differ; {sound}");
    }

    private void Shoot(ConsoleState mine, string name)
    {
        var path = Path.Combine(outputFolder, $"{shots++:D3}-{name}-f{mine.Frame}.png");
        if (emulatorFailure is not null)
        {
            pictures.Write(mine.Rgb, mine.Width, mine.Rgb, mine.Width, path);
            return;
        }

        var renderer = emulator.Renderer!;
        pictures.Write(mine.Rgb, mine.Width, renderer.Rgb, renderer.Width, path);
    }

    private string Summary()
    {
        var lines = new List<string>();
        foreach (var failure in new[] { recompiled.Failure, interpreted.Failure, stopReason })
        {
            if (failure is not null)
            {
                lines.Add($"CRASH {failure}");
            }
        }

        if (interpreterDifference is null)
        {
            lines.Add($"interpreter: equal for {framesCompared} frames (RAM, VRAM, CRAM, VSRAM, VDP registers, picture, sound writes)");
        }
        else
        {
            lines.Add($"interpreter: DIFFERS at {interpreterDifference}");
        }

        if (emulatorFailure is not null)
        {
            lines.Add(emulatorFailure);
        }

        lines.Add($"emulator: picture differs in {emulatorPictureFrames} frames{First(firstEmulatorPicture)}, RAM in {emulatorRamFrames}{First(firstEmulatorRam)}, sound writes in {emulatorSoundFrames}{First(firstEmulatorSound)}");
        return string.Join("\n", lines);
    }

    private string First(long? frame)
    {
        if (frame is null)
        {
            return "";
        }

        return $" (first {frame})";
    }
}
