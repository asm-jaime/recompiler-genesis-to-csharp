using System.Diagnostics;
using System.Security.Cryptography;
using GenesisRecompiler.Runtime;
using GenesisRecompiler.Runtime.Hardware;

namespace GenesisRecompiler.Host;

public sealed class GameHost(string title, string romSha1, Func<RecompiledMachine, IRecompiledProgram> createProgram)
{
    private const int FrameWidth = 320;
    private const int FrameHeight = 224;
    private const int QueuedAudioLimit = 2048 * 4;
    private const int SaveCheckInterval = 60;
    private const string DefaultRom = "rom.bin";
    private const string SettingsFile = "input.settings";
    private const string CrashReport = "crash.txt";

    public int Main(string[] args)
    {
        return args switch
        {
            [] => Play(DefaultRom),
            ["--script", var scriptPath, var outputFolder] => Script(DefaultRom, scriptPath, outputFolder),
            ["--script", var scriptPath, var outputFolder, var romPath] => Script(romPath, scriptPath, outputFolder),
            [var romPath] when romPath.StartsWith("--") is false => Play(romPath),
            _ => Usage()
        };
    }

    private int Usage()
    {
        Console.Error.WriteLine($"""
            {title}
              [ROM_FILE]                                   play in a window; ROM_FILE defaults to {DefaultRom}
              --script SCRIPT_FILE OUTPUT_FOLDER [ROM_FILE] run a button script without a window, write PNG shots and count video port accesses
            """);
        return 2;
    }

    private byte[]? LoadRom(string romPath)
    {
        if (File.Exists(romPath) is false)
        {
            Console.Error.WriteLine($"{title}: no ROM at {Path.GetFullPath(romPath)}; pass the path of your own copy of the game");
            return null;
        }

        var rom = File.ReadAllBytes(romPath);
        var sha1 = Convert.ToHexStringLower(SHA1.HashData(rom));
        if (sha1 != romSha1)
        {
            Console.Error.WriteLine($"{title}: {romPath} has SHA-1 {sha1}; this program was recompiled from {romSha1}");
            return null;
        }

        return rom;
    }

    private GenesisConsole Start(byte[] rom, string savePath, AudioOutput? audio)
    {
        byte[]? save = null;
        if (File.Exists(savePath))
        {
            save = File.ReadAllBytes(savePath);
        }

        var console = new GenesisConsole(rom, createProgram, save);
        if (audio is not null)
        {
            console.EnableSound(audio.Submit);
        }

        return console;
    }

    private int Play(string romPath)
    {
        var rom = LoadRom(romPath);
        if (rom is null)
        {
            return 1;
        }

        var savePath = Path.ChangeExtension(romPath, ".sram");
        var settingsFile = new InputSettingsFile(SettingsFile);
        var controls = new ApplicationControls { LeftStickMoves = true, Bindings = settingsFile.Load() };
        Sdl.SDL_SetHint("SDL_GAMECONTROLLER_USE_BUTTON_LABELS", "1");
        using var window = new GameWindow(title, FrameWidth, FrameHeight, controls);
        using var audio = OpenAudio();
        var console = Start(rom, savePath, audio);
        var saved = console.Bus.Sram.ToArray();
        var clock = Stopwatch.StartNew();
        var shownFrames = 0L;
        console.FrameCompleted = () =>
        {
            if (window.PollControls() is false)
            {
                throw new OperationCanceledException();
            }

            console.SetButtons(controls.AdvanceTick().Held, GenesisButtons.None);
            window.Show(Frame(console));
            shownFrames++;
            if (console.Frames % SaveCheckInterval == 0)
            {
                SaveChanges(savePath, console, saved);
            }

            if (audio is not null && audio.DeviceLost is false)
            {
                while (audio.QueuedBytes > QueuedAudioLimit)
                {
                    Thread.Sleep(1);
                }

                return;
            }

            var ahead = shownFrames * 1000.0 / console.FramesPerSecond - clock.Elapsed.TotalMilliseconds;
            if (ahead > 1)
            {
                Thread.Sleep((int)ahead);
            }
        };
        var result = Run(console);
        SaveChanges(savePath, console, saved);
        return result;
    }

    private int Script(string romPath, string scriptPath, string outputFolder)
    {
        var rom = LoadRom(romPath);
        if (rom is null)
        {
            return 1;
        }

        var script = new ButtonScript(File.ReadAllLines(scriptPath));
        var console = new GenesisConsole(rom, createProgram);
        var videoAccesses = console.CountVideoAccesses();
        var png = new PngWriter();
        var shots = 0;
        void Shoot(string name)
        {
            png.Write(Frame(console), Path.Combine(outputFolder, $"{shots:D3}-{name}-f{console.Frames}.png"));
            shots++;
        }

        console.FrameCompleted = () =>
        {
            var step = script.Advance(console.Frames);
            foreach (var name in step.Shots)
            {
                Shoot(name);
            }

            if (step.Finished)
            {
                Shoot("end");
                throw new OperationCanceledException();
            }

            console.SetButtons(step.Held, GenesisButtons.None);
        };
        var result = Run(console);
        if (result != 0)
        {
            Shoot("crash");
        }

        Console.WriteLine($"script ran {console.Frames} frames; {shots} shots in {outputFolder}");
        Console.WriteLine(videoAccesses.Report());
        return result;
    }

    private int Run(GenesisConsole console)
    {
        try
        {
            console.Run();
            return 0;
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (Exception failure)
        {
            var machine = console.Machine;
            var registers = string.Join(" ", machine.DataRegisters.Select((value, index) => $"D{index}={value:X8}"))
                + " " + string.Join(" ", machine.AddressRegisters.Select((value, index) => $"A{index}={value:X8}"));
            var report = $"{title} stopped at frame {console.Frames}, instruction {machine.ProgramCounter:X6}, SR {machine.Status:X4}\n"
                + $"{failure.GetType().Name}: {failure.Message}\n{registers}\n\n{failure.StackTrace}\n";
            File.WriteAllText(CrashReport, report);
            Console.Error.WriteLine(report.Split('\n')[0]);
            Console.Error.WriteLine(report.Split('\n')[1]);
            Console.Error.WriteLine($"report {Path.GetFullPath(CrashReport)}");
            return 1;
        }
    }

    private AudioOutput? OpenAudio()
    {
        try
        {
            return new AudioOutput(new SdlAudioDevice());
        }
        catch (Exception failure) when (failure is InvalidOperationException or NotSupportedException or DllNotFoundException)
        {
            Console.Error.WriteLine($"no sound: {failure.Message}");
            return null;
        }
    }

    private GenesisFrame Frame(GenesisConsole console)
    {
        var renderer = console.Renderer;
        var rgb = new byte[FrameWidth * FrameHeight * 3];
        var offset = (FrameWidth - renderer.Width) / 2;
        for (var line = 0; line < FrameHeight; line++)
        {
            renderer.Rgb.AsSpan(line * renderer.Width * 3, renderer.Width * 3).CopyTo(rgb.AsSpan((line * FrameWidth + offset) * 3));
        }

        return new GenesisFrame(FrameWidth, FrameHeight, rgb);
    }

    private void SaveChanges(string path, GenesisConsole console, byte[] saved)
    {
        if (console.Bus.SramEnd <= console.Bus.SramStart || console.Bus.Sram.AsSpan().SequenceEqual(saved))
        {
            return;
        }

        console.Bus.Sram.CopyTo(saved, 0);
        File.WriteAllBytes(path, console.Bus.Sram);
        Console.WriteLine($"game saved to {Path.GetFullPath(path)}");
    }
}
