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
        var player = PlayerTwo.Load(files.Folder, "sample", files.Hash);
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
        var disabled = PlayerTwo.Load(files.Folder, "sample", null);
        var changed = PlayerTwo.Load(files.Folder, "sample", new string('0', 64));
        var other = PlayerTwo.Load(files.Folder, "revision", files.Hash);

        // Assert
        disabled.Enabled.Should().BeFalse();
        changed.Enabled.Should().BeFalse();
        other.Enabled.Should().BeFalse();
    }

    [Test]
    public void player_two_should_skip_incompatible_assemblies_and_malformed_profiles()
    {
        // Arrange
        using var incompatible = new ModFiles(typeof(PlayerTwoTests).Assembly.Location);
        using var malformed = new ModFiles(typeof(PlayerTwoV1).Assembly.Location);
        malformed.WriteManifest("genesis.player-two/1", "FFFF 0004 2");

        // Act
        var missingEntry = PlayerTwo.Load(incompatible.Folder, "sample", incompatible.Hash);
        var invalidOffset = PlayerTwo.Load(malformed.Folder, "sample", malformed.Hash);

        // Assert
        missingEntry.Enabled.Should().BeFalse();
        invalidOffset.Enabled.Should().BeFalse();
    }

    [Test]
    public void player_two_should_skip_a_mod_declaring_another_contract()
    {
        // Arrange
        using var files = new ModFiles(typeof(PlayerTwoV1).Assembly.Location);
        files.WriteManifest("genesis.player-two/2", "0002 0004 2");

        // Act
        var player = PlayerTwo.Load(files.Folder, "sample", files.Hash);

        // Assert
        player.Enabled.Should().BeFalse();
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

        public void Dispose()
        {
            Directory.Delete(Folder, true);
        }
    }
}
