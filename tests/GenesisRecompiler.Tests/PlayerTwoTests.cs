using System.Security.Cryptography;
using FluentAssertions;
using GenesisRecompiler.Comparator;
using GenesisRecompiler.Host;
using GenesisRecompiler.Runtime.Hardware;

namespace GenesisRecompiler.Tests;

public sealed class PlayerTwoTests
{
    [Test]
    public void player_two_should_react_to_two_positions_and_preserve_player_one()
    {
        // Arrange
        using var files = new ModFiles(typeof(PlayerTwoV1).Assembly.Location);
        var player = GameMods.Load(files.Folder, "sample", files.Hash);
        var console = new GenesisConsole(new byte[1024], machine => new InterpretedProgram(machine));
        console.Bus.Ram[3] = 10;
        console.Bus.Ram[5] = 9;

        // Act
        player.SetButtons(console, GenesisButtons.Left | GenesisButtons.A);
        var first = console.Bus.Controllers.First;
        var second = console.Bus.Controllers.Second;
        console.Bus.Ram[3] = 13;
        player.SetButtons(console, GenesisButtons.Start);

        // Assert
        first.Should().Be(GenesisButtons.Left | GenesisButtons.A);
        second.Should().Be(GenesisButtons.Up);
        console.Bus.Controllers.First.Should().Be(GenesisButtons.Start);
        console.Bus.Controllers.Second.Should().Be(GenesisButtons.Down);
    }

    [Test]
    public void player_two_should_skip_unapproved_builds_and_profiles_for_another_rom()
    {
        // Arrange
        using var files = new ModFiles(typeof(PlayerTwoV1).Assembly.Location);

        // Act
        var disabled = GameMods.Load(files.Folder, "sample", null);
        var changed = GameMods.Load(files.Folder, "sample", new string('0', 64));
        var other = GameMods.Load(files.Folder, "revision", files.Hash);

        // Assert
        disabled.HasPlayerTwo.Should().BeFalse();
        changed.HasPlayerTwo.Should().BeFalse();
        other.HasPlayerTwo.Should().BeFalse();
    }

    [Test]
    public void player_two_should_skip_incompatible_assemblies_and_malformed_profiles()
    {
        // Arrange
        using var incompatible = new ModFiles(typeof(PlayerTwoTests).Assembly.Location);
        using var malformed = new ModFiles(typeof(PlayerTwoV1).Assembly.Location);
        malformed.WriteManifest("genesis.player-two/1", "FFFF 0004 2");

        // Act
        var missingEntry = GameMods.Load(incompatible.Folder, "sample", incompatible.Hash);
        var invalidOffset = GameMods.Load(malformed.Folder, "sample", malformed.Hash);

        // Assert
        missingEntry.HasPlayerTwo.Should().BeFalse();
        invalidOffset.HasPlayerTwo.Should().BeFalse();
    }

    [Test]
    public void player_two_should_skip_a_mod_declaring_another_contract()
    {
        // Arrange
        using var files = new ModFiles(typeof(PlayerTwoV1).Assembly.Location);
        files.WriteManifest("genesis.player-two/2", "0002 0004 2");

        // Act
        var player = GameMods.Load(files.Folder, "sample", files.Hash);

        // Assert
        player.HasPlayerTwo.Should().BeFalse();
    }

    [Test]
    public void follower_should_wait_for_the_playfield_before_sending_buttons()
    {
        // Arrange
        var player = new PlayerTwoV1("0002 0004 2");

        // Act
        var action = player.Choose(new byte[6]);

        // Assert
        action.Should().Be("None");
    }

    [Test]
    public void game_mods_should_load_independent_contracts_and_keep_unmatched_pixels()
    {
        // Arrange
        using var files = new ModFiles(typeof(PlayerTwoV1).Assembly.Location);
        var skinHash = files.AddSkin();

        // Act
        var mods = GameMods.Load(files.Folder, "sample", files.Hash + "\n" + skinHash);
        var console = new GenesisConsole(new byte[1024], machine => new InterpretedProgram(machine));
        mods.Attach(console);

        // Assert
        mods.HasPlayerTwo.Should().BeTrue();
        var recolor = console.Renderer.SpriteColor!;
        recolor(20, 17, 0x112233).Should().Be(0xABCDEF);
        recolor(21, 17, 0x112233).Should().Be(0x112233);
        recolor(20, 33, 0x112233).Should().Be(0x112233);
        recolor(20, 17, 0x222222).Should().Be(0x222222);
    }

    [Test]
    public void game_mods_should_reject_competing_skins_without_disabling_player_two()
    {
        // Arrange
        using var files = new ModFiles(typeof(PlayerTwoV1).Assembly.Location);
        var skinHash = files.AddSkin();
        File.Copy(Path.Combine(files.Folder, "skin.json"), Path.Combine(files.Folder, "other.json"));
        File.Copy(Path.Combine(files.Folder, "skin.dll"), Path.Combine(files.Folder, "other.dll"));

        // Act
        var mods = GameMods.Load(files.Folder, "sample", files.Hash + "\n" + skinHash);
        var console = new GenesisConsole(new byte[1024], machine => new InterpretedProgram(machine));
        mods.Attach(console);

        // Assert
        mods.HasPlayerTwo.Should().BeTrue();
        console.Renderer.SpriteColor.Should().BeNull();
    }

    private sealed class ModFiles : IDisposable
    {
        public string Folder { get; } = Directory.CreateTempSubdirectory().FullName;
        public string Hash { get; }

        public ModFiles(string assembly)
        {
            var bytes = File.ReadAllBytes(assembly);
            File.WriteAllBytes(Path.Combine(Folder, "pad2.dll"), bytes);
            Hash = Convert.ToHexString(SHA256.HashData(bytes));
            WriteManifest("genesis.player-two/1", "0002 0004 2");
        }

        public void WriteManifest(string contract, string settings)
        {
            File.WriteAllText(Path.Combine(Folder, "pad2.json"),
                $$"""{ "contract": "{{contract}}", "profiles": { "sample": "{{settings}}" } }""");
        }

        public string AddSkin()
        {
            var bytes = File.ReadAllBytes(typeof(SpriteColorV1).Assembly.Location);
            File.WriteAllBytes(Path.Combine(Folder, "skin.dll"), bytes);
            File.WriteAllText(Path.Combine(Folder, "skin.json"),
                """{ "contract": "genesis.sprite-color/1", "profiles": { "sample": "10 20 1 112233=ABCDEF" } }""");
            return Convert.ToHexString(SHA256.HashData(bytes));
        }

        public void Dispose()
        {
            Directory.Delete(Folder, true);
        }
    }
}
