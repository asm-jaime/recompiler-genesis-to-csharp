using FluentAssertions;
using GenesisRecompiler.Host;
using GenesisRecompiler.Runtime.Hardware;
using GenesisRecompiler.Tests.Programs;

namespace GenesisRecompiler.Tests;

public sealed class SoundResourceTests
{
    [Test]
    public void sound_requests_should_be_found_for_a_hand_assembled_sound_routine()
    {
        // Arrange
        var rom = new VideoPortProgram()
            .Words(0x13FC, 0x008D, 0x00C0, 0x0011, 0x13FC, 0x0005, 0x00C0, 0x0011)
            .Words(0x13FC, 0x0092, 0x00C0, 0x0011).WaitFrames(2)
            .Words(0x13FC, 0x009F, 0x00C0, 0x0011).Build();
        var sounds = new SoundResources();

        // Act
        var console = new ConsoleProgram().RunFrames(rom, 4, target => target.EnableSound(_ => { }, sounds));

        // Assert
        console.Audio!.Failure.Should().BeNull();
        var tone = sounds.Recordings().Should().ContainSingle().Subject;
        tone.Name.Should().Be("psg1-093-1766");
        tone.Samples.Length.Should().BeGreaterThan(1000);
        tone.Samples.Should().Contain((short)0).And.Contain((short)(2649 * 4));
    }

    [Test]
    public void wav_resources_should_play_a_recorded_request_with_the_same_samples()
    {
        // Arrange
        var folder = Directory.CreateTempSubdirectory();
        var files = new SoundResourceFiles(folder.FullName, "test-rom");
        var sounds = new SoundResources();
        var original = RenderDac(sounds);
        files.Write(sounds);
        var path = Directory.GetFiles(folder.FullName, "*.wav", SearchOption.AllDirectories).Single();
        var codec = new PcmWave();
        var recorded = codec.Read(path);

        // Act
        var loaded = files.Load();
        var unchanged = RenderDac(loaded);
        var replay = new SoundResources();
        replay.Replace(sounds.Recordings().Single().Name, recorded);
        var fromWave = RenderDac(replay);
        File.Delete(path);
        codec.Write(path, new SoundClip(44100, [0]));
        files.Write(sounds);
        var edits = files.Load();
        var edited = RenderDac(edits);

        // Assert
        loaded.Replacements.Should().Be(0);
        unchanged.Should().Equal(original);
        replay.Replacements.Should().Be(2);
        fromWave.Should().Equal(original);
        edits.Replacements.Should().Be(2);
        edited.Should().NotEqual(original);
        codec.Read(path).Samples.Should().Equal((short)0);
        folder.Delete(true);
    }

    [Test]
    public void wav_resources_should_refuse_truncated_audio_and_keep_live_sound()
    {
        // Arrange
        var folder = Directory.CreateTempSubdirectory();
        var files = new SoundResourceFiles(folder.FullName, "test-rom");
        var sounds = new SoundResources();
        var original = RenderDac(sounds);
        files.Write(sounds);
        var path = Directory.GetFiles(folder.FullName, "*.wav", SearchOption.AllDirectories).Single();
        File.WriteAllBytes(path, File.ReadAllBytes(path)[..^1]);

        // Act
        var loaded = files.Load();

        // Assert
        files.Refusals.Should().ContainSingle();
        RenderDac(loaded).Should().Equal(original);
        folder.Delete(true);
    }

    [Test]
    public void game_host_should_extract_and_play_edited_tones_and_bypass_them_with_original()
    {
        // Arrange
        var folder = Directory.CreateTempSubdirectory();
        var rom = new VideoPortProgram()
            .Words(0x13FC, 0x008D, 0x00C0, 0x0011, 0x13FC, 0x0005, 0x00C0, 0x0011)
            .Words(0x13FC, 0x0092, 0x00C0, 0x0011).WaitFrames(2)
            .Words(0x13FC, 0x009F, 0x00C0, 0x0011).Build();
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA1.HashData(rom));
        var host = new GameHost("Tone", hash, machine => new Comparator.InterpretedProgram(machine));
        var script = Path.Combine(folder.FullName, "script.txt");
        var game = Path.Combine(folder.FullName, "game.bin");
        var resources = Path.Combine(folder.FullName, "resources");
        var mix = Path.Combine(folder.FullName, "sound.wav");
        File.WriteAllBytes(game, rom);
        File.WriteAllText(script, "wait 5");

        // Act
        host.Main(["--extract", script, resources, game]);
        var path = Directory.GetFiles(resources, "*.wav", SearchOption.TopDirectoryOnly);
        var tone = Directory.GetFiles(Path.Combine(resources, "sounds"), "*.wav").Single();
        host.Main(["--script", script, folder.FullName, game]);
        var live = File.ReadAllBytes(mix);
        File.Delete(tone);
        new PcmWave().Write(tone, new SoundClip(44100, [0]));
        host.Main(["--script", script, folder.FullName, game]);
        var muted = File.ReadAllBytes(mix);
        host.Main(["--original", "--script", script, folder.FullName, game]);

        // Assert
        path.Should().BeEmpty();
        muted.Should().NotEqual(live);
        File.ReadAllBytes(mix).Should().Equal(live);
        folder.Delete(true);
    }

    private short[] RenderDac(SoundResources sounds)
    {
        var samples = new List<short>();
        var audio = new GenesisAudio(samples.AddRange, 53693175, sounds);
        for (var pass = 0; pass < 2; pass++)
        {
            var start = pass * 896040L;
            audio.Renderer.SetFmRegister(start, 0x2B, 128);
            for (var index = 0; index < 150; index++)
            {
                audio.Renderer.SetFmRegister(start + index * 4032, 0x2A, (byte)(64 + index % 128));
            }
            audio.Renderer.SetFmRegister(start + 604800, 0x2B, 0);
            audio.FinishFrame(start + 896040);
        }
        return samples.ToArray();
    }
}
