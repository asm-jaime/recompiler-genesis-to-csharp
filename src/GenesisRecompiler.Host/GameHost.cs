using System.Diagnostics;
using System.Security.Cryptography;
using GenesisRecompiler.Runtime;
using GenesisRecompiler.Runtime.Hardware;
using GenesisRecompiler.Runtime.Video;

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
    private const string ResourcesFolder = "resources";
    private const string ShotsFolder = "shots";
    private const string ResourceIndex = "resources.txt";
    private const string OriginalOption = "--original";
    private const string NoModsOption = "--no-mods";
    private bool original;
    private bool disableMods;

    public string SoundWriteHash { get; private set; } = "";
    public int ChangedPrograms { get; private set; }

    public int Main(string[] args)
    {
        original = args.Contains(OriginalOption);
        disableMods = original || args.Contains(NoModsOption);
        return args.Where(argument => argument is not (OriginalOption or NoModsOption)).ToArray() switch
        {
            [] => Play(DefaultRom),
            ["--script", var scriptPath, var outputFolder] => Script(DefaultRom, scriptPath, outputFolder),
            ["--script", var scriptPath, var outputFolder, var romPath] => Script(romPath, scriptPath, outputFolder),
            ["--extract", var scriptPath, var resourcesFolder] => Extract(DefaultRom, scriptPath, resourcesFolder),
            ["--extract", var scriptPath, var resourcesFolder, var romPath] => Extract(romPath, scriptPath, resourcesFolder),
            [var romPath] when romPath.StartsWith("--") is false => Play(romPath),
            _ => Usage()
        };
    }

    private int Usage()
    {
        Console.Error.WriteLine($"""
            {title}
              [--original] [ROM_FILE]                      play in a window; ROM_FILE defaults to {DefaultRom}
              --script SCRIPT_FILE OUTPUT_FOLDER [ROM_FILE] run windowless and write PNG shots and stereo sound.wav
              --extract SCRIPT_FILE RESOURCES_FOLDER [ROM_FILE] export indexed PNGs, palettes, mono WAV files and Z80 assembly
            in the window F12 saves graphics, sounds and Z80 programs used so far into {ResourcesFolder}/ next to ROM_FILE
            play and --script load edited PNGs, WAV files and Z80 assembly from {ResourcesFolder}/
            --no-mods skips trusted DLLs in mods/ beside the executable
            --original disables mods and uses the game's own graphics and sound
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

    private GenesisConsole Start(byte[] rom, string savePath)
    {
        byte[]? save = null;
        if (File.Exists(savePath))
        {
            save = File.ReadAllBytes(savePath);
        }

        return new GenesisConsole(rom, createProgram, save);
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
        var console = Start(rom, savePath);
        var mods = GameMods.Start(romSha1, disableMods);
        mods.Attach(console);
        var saved = console.Bus.Sram.ToArray();
        var uploads = console.RecordUploads();
        LoadResources(console, romPath);
        var resources = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(romPath))!, ResourcesFolder);
        var files = new SoundResourceFiles(resources, romSha1);
        var programs = LoadPrograms(resources);
        console.UseZ80Programs(programs);
        var sounds = LoadSounds(files);
        console.EnableSound(block => audio?.Submit(block), sounds);
        var clock = Stopwatch.StartNew();
        var shownFrames = 0L;
        console.FrameCompleted = () =>
        {
            if (window.PollControls() is false)
            {
                throw new OperationCanceledException();
            }

            if (controls.TakeKeyPress(Sdl.KeyF12))
            {
                Console.WriteLine(new ResourceExtractor().Write(uploads, resources).Report(resources));
                Console.WriteLine(files.Write(sounds));
                Console.WriteLine(new Z80ProgramFiles(resources, romSha1).Write(programs));
            }

            mods.SetButtons(console, controls.AdvanceTick().Held);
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
        return RunScript(romPath, scriptPath, outputFolder, null);
    }

    private int Extract(string romPath, string scriptPath, string resourcesFolder)
    {
        return RunScript(romPath, scriptPath, Path.Combine(resourcesFolder, ShotsFolder), resourcesFolder);
    }

    private int RunScript(string romPath, string scriptPath, string outputFolder, string? resourcesFolder)
    {
        var rom = LoadRom(romPath);
        if (rom is null)
        {
            return 1;
        }

        var script = new ButtonScript(File.ReadAllLines(scriptPath));
        var console = new GenesisConsole(rom, createProgram);
        var mods = GameMods.Start(romSha1, disableMods || resourcesFolder is not null);
        mods.Attach(console);
        var videoAccesses = console.CountVideoAccesses();
        using var soundWrites = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        console.Bus.PortWritten += write =>
        {
            if (write.Device is "YM" or "PSG")
            {
                ReadOnlySpan<byte> bytes = [(byte)(write.Address >> 16), (byte)(write.Address >> 8), (byte)write.Address, (byte)write.Value];
                soundWrites.AppendData(bytes);
            }
        };
        var programs = new Z80Programs();
        VideoUploadRecorder? uploads = null;
        ReplacedPatterns? replaced = null;
        if (resourcesFolder is not null)
        {
            console.UseZ80Programs(programs);
            uploads = console.RecordUploads();
        }
        else
        {
            replaced = LoadResources(console, romPath);
            if (original is false)
            {
                programs = LoadPrograms(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(romPath))!, ResourcesFolder));
                console.UseZ80Programs(programs);
            }
        }

        var folder = resourcesFolder ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(romPath))!, ResourcesFolder);
        var files = new SoundResourceFiles(folder, romSha1);
        var sounds = resourcesFolder switch
        {
            null when original => null,
            null => LoadSounds(files),
            _ => new SoundResources()
        };
        using var mix = resourcesFolder switch
        {
            null => new ScriptAudio(outputFolder),
            _ => null
        };
        console.EnableSound(block => mix?.Submit(block), sounds);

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

            mods.SetButtons(console, step.Held);
        };
        var result = Run(console);
        if (result != 0)
        {
            Shoot("crash");
        }

        Console.WriteLine($"script ran {console.Frames} frames; {shots} shots in {outputFolder}");
        Console.WriteLine(videoAccesses.Report());
        Console.WriteLine(console.Bus.SoundWrites.Report());
        var counts = console.Bus.SoundWrites;
        Console.WriteLine($"68000 sound writes: {counts.Typed} typed, {counts.MainFm + counts.MainPsg - counts.Typed} through memory");
        SoundWriteHash = Convert.ToHexString(soundWrites.GetHashAndReset());
        ChangedPrograms = programs.Changed;
        Console.WriteLine($"sound port writes SHA256: {SoundWriteHash}");
        Console.WriteLine($"Z80 uploads assembled from text: {programs.Applied}, changed: {ChangedPrograms}");
        Console.WriteLine($"sounds played from edited WAV files: {sounds?.Replacements ?? 0}");
        if (console.Audio?.Failure is { } failure)
        {
            Console.Error.WriteLine($"audio stopped: {failure}");
            result = 1;
        }
        if (replaced is not null)
        {
            Console.WriteLine($"pixels drawn from edited graphics: {replaced.ReplacedPixels}");
        }
        if (uploads is not null && resourcesFolder is not null && sounds is not null)
        {
            Console.WriteLine(new Z80ProgramFiles(resourcesFolder, romSha1).Write(programs));
            Console.WriteLine(new ResourceExtractor().Write(uploads, resourcesFolder).Report(resourcesFolder));
            Console.WriteLine(files.Write(sounds));
        }
        return result;
    }

    private Z80Programs LoadPrograms(string resources)
    {
        if (original)
        {
            return new Z80Programs();
        }

        var files = new Z80ProgramFiles(resources, romSha1);
        var programs = files.Load();
        foreach (var refusal in files.Refusals)
        {
            Console.Error.WriteLine(refusal);
        }
        return programs;
    }

    private SoundResources LoadSounds(SoundResourceFiles files)
    {
        if (original)
        {
            return new SoundResources();
        }

        var sounds = files.Load();
        foreach (var refusal in files.Refusals)
        {
            Console.Error.WriteLine(refusal);
        }
        return sounds;
    }

    private ReplacedPatterns? LoadResources(GenesisConsole console, string romPath)
    {
        var folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(romPath))!, ResourcesFolder);
        if (original || File.Exists(Path.Combine(folder, ResourceIndex)) is false)
        {
            return null;
        }

        var loading = new ResourceLoader().Load(folder);
        foreach (var refusal in loading.Refusals)
        {
            Console.Error.WriteLine(refusal);
        }

        Console.WriteLine(loading.Report(folder));
        return console.DrawArtwork(loading.Artwork);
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
