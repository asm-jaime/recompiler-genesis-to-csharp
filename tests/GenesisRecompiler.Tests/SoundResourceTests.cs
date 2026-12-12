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

    [Test]
    public void dac_resources_should_replace_the_attack_and_leave_concurrent_psg_audio_intact()
    {
        // Arrange
        var sounds = new SoundResources();
        var original = RenderDac(sounds, withTone: true);
        var clip = sounds.Recordings().Single(recording => recording.Name.StartsWith("dac-"));
        var mute = new SoundResources();
        mute.Replace(clip.Name, new SoundClip(22050, [0]));

        // Act
        var edited = RenderDac(mute, withTone: true);
        var silent = RenderDac(new SoundResources(), true, true);

        // Assert
        clip.Samples[0].Should().Be(-16384);
        edited.Should().NotEqual(original);
        edited.Should().Equal(silent);
    }

    [Test]
    public void fm_resources_should_stop_replacing_a_voice_when_its_pitch_changes()
    {
        // Arrange
        var sounds = new SoundResources();
        RenderNote(sounds);
        var clip = sounds.Recordings().Single();
        var edited = new SoundResources();
        edited.Replace(clip.Name, new SoundClip(44100, [0]));

        // Act
        var original = RenderNote(new SoundResources());
        var muted = RenderNote(edited);

        // Assert
        clip.Name.Should().StartWith("fm1-");
        clip.Samples.Length.Should().Be(400);
        edited.Replacements.Should().Be(1);
        muted.Should().NotEqual(original);
        muted.Skip(1000).Distinct().Count().Should().BeGreaterThan(20);
    }

    [Test]
    public void sound_resources_should_keep_one_intact_tone_when_a_repeat_lasts_longer()
    {
        // Arrange
        var sounds = new SoundResources();
        var audio = new GenesisAudio(_ => { }, 53693175, sounds);
        var renderer = audio.Renderer;
        renderer.WritePsg(0, 0x8D);
        renderer.WritePsg(0, 0x05);
        renderer.WritePsg(0, 0x92);
        renderer.WritePsg(100800, 0x9F);
        var first = sounds.Recordings().Single();

        // Act
        renderer.WritePsg(201600, 0x92);
        renderer.WritePsg(504000, 0x9F);
        var repeated = sounds.Recordings().Single();

        // Assert
        repeated.Starts.Should().Be(2);
        repeated.Samples.Should().Equal(first.Samples);
    }

    [Test]
    public void dac_resources_should_keep_original_timing_across_frames_and_short_bursts()
    {
        // Arrange
        var samples = new List<short>();
        var original = new List<short>();
        var sounds = new SoundResources();
        var audio = new GenesisAudio(samples.AddRange, 53203424, sounds);
        var reference = new GenesisAudio(original.AddRange, 53203424);

        // Act
        foreach (var renderer in new[] { audio.Renderer, reference.Renderer })
        {
            renderer.SetFmRegister(0, 0x2B, 128);
            renderer.SetFmRegister(10000, 0x2A, 0);
            renderer.SetFmRegister(12000, 0x2A, 255);
            for (var index = 0; index < 50; index++)
            {
                renderer.SetFmRegister(880000 + index * 3000, 0x2A, (byte)index);
            }
            renderer.SetFmRegister(1100000, 0x2B, 0);
            renderer.FinishFrame();
        }

        // Assert
        samples.Should().Equal(original);
        sounds.Recordings().Should().ContainSingle();
    }

    [Test]
    public void dac_resources_should_distinguish_bursts_with_the_same_silent_lead_in()
    {
        // Arrange
        var sounds = new SoundResources();
        var renderer = new GenesisAudio(_ => { }, 53693175, sounds).Renderer;

        // Act
        foreach (var start in new[] { 0L, 896040L })
        {
            renderer.SetFmRegister(start, 0x2B, 128);
            for (var index = 0; index < 32; index++)
            {
                renderer.SetFmRegister(start + index * 4000, 0x2A, 128);
            }
            for (var index = 0; index < 64; index++)
            {
                var value = start switch
                {
                    0 => (byte)(128 + index),
                    _ => (byte)(128 - index)
                };
                renderer.SetFmRegister(start + (32 + index) * 4000, 0x2A, value);
            }
            renderer.SetFmRegister(start + 400000, 0x2B, 0);
            renderer.FinishFrame();
        }

        // Assert
        sounds.Recordings().Should().HaveCount(2);
        sounds.Recordings().Should().OnlyContain(clip => clip.Starts == 1);
    }

    [Test]
    public void wav_resources_should_treat_a_regenerated_file_as_original_when_the_performance_changes()
    {
        // Arrange
        var folder = Directory.CreateTempSubdirectory();
        var files = new SoundResourceFiles(folder.FullName, "test-rom");
        var first = new SoundResources();
        RenderDac(first);
        files.Write(first);
        File.Delete(Directory.GetFiles(folder.FullName, "*.wav", SearchOption.AllDirectories).Single());
        var second = new SoundResources();
        var renderer = new GenesisAudio(_ => { }, 53693175, second).Renderer;
        renderer.SetFmRegister(0, 0x2B, 128);
        for (var index = 0; index < 120; index++)
        {
            renderer.SetFmRegister(index * 4032, 0x2A, (byte)(64 + index));
        }
        renderer.SetFmRegister(483840, 0x2B, 0);

        // Act
        files.Write(second);
        var loaded = files.Load();
        RenderDac(loaded);

        // Assert
        loaded.Replacements.Should().Be(0);
        folder.Delete(true);
    }

    private short[] RenderNote(SoundResources sounds)
    {
        var samples = new List<short>();
        var audio = new GenesisAudio(samples.AddRange, 53693175, sounds);
        var renderer = audio.Renderer;
        renderer.SetFmRegister(0, 0x30, 1);
        renderer.SetFmRegister(0, 0x50, 31);
        renderer.SetFmRegister(0, 0xB0, 7);
        renderer.SetFmRegister(0, 0xA4, 0x22);
        renderer.SetFmRegister(0, 0xA0, 0x69);
        renderer.SetFmRegister(0, 0x28, 0x10);
        renderer.SetFmRegister(403200, 0xA0, 0x96);
        renderer.SetFmRegister(806400, 0x28, 0);
        renderer.FinishFrame();
        return samples.ToArray();
    }

    private short[] RenderDac(SoundResources sounds, bool silence = false, bool withTone = false)
    {
        var samples = new List<short>();
        var audio = new GenesisAudio(samples.AddRange, 53693175, sounds);
        for (var pass = 0; pass < 2; pass++)
        {
            var start = pass * 896040L;
            if (withTone)
            {
                audio.Renderer.WritePsg(start, 0x8D);
                audio.Renderer.WritePsg(start, 0x05);
                audio.Renderer.WritePsg(start, 0x92);
            }
            audio.Renderer.SetFmRegister(start, 0x2B, 128);
            for (var index = 0; index < 150; index++)
            {
                var value = silence switch
                {
                    true => 128,
                    false => 64 + index % 128
                };
                audio.Renderer.SetFmRegister(start + index * 4032, 0x2A, (byte)value);
            }
            audio.Renderer.SetFmRegister(start + 604800, 0x2B, 0);
            audio.FinishFrame(start + 896040);
        }
        return samples.ToArray();
    }
}
