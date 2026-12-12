using FluentAssertions;
using GenesisRecompiler.Runtime.Hardware;
using GenesisRecompiler.Tests.Programs;

namespace GenesisRecompiler.Tests;

public sealed class SoundTests
{
    [Test]
    public void recompiled_routines_should_equal_the_reference_when_sound_writes_are_lowered()
    {
        // Arrange
        var rom = Program();
        var writes = new List<GenesisPortWrite>();
        var reference = new List<GenesisPortWrite>();

        // Act
        var recompiled = new ConsoleProgram().RunFrames(rom, 2, console => console.Bus.PortWritten = writes.Add);
        var interpreted = new ConsoleProgram().RunFrames(rom, 2, machine => new Comparator.InterpretedProgram(machine),
            console => console.Bus.PortWritten = reference.Add, _ => { });

        // Assert
        writes.Should().Equal(reference).And.HaveCount(7);
        recompiled.Machine.Status.Should().Be(interpreted.Machine.Status);
        recompiled.Machine.DataRegisters.Should().Equal(interpreted.Machine.DataRegisters);
        recompiled.Bus.SoundWrites.Typed.Should().Be(7);
    }

    [Test]
    public void sound_renderer_should_give_the_same_samples_as_the_synthesizer_behind_the_ports()
    {
        // Arrange
        var samples = new List<short>();

        // Act
        var console = new ConsoleProgram().RunFrames(Program(), 2, target => target.EnableSound(samples.AddRange));

        // Assert
        console.Audio!.Failure.Should().BeNull();
        var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(samples.ToArray().AsSpan());
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).Should().Be("B09C5B72E130DF0609AF5DE828675D5FFBE165291EBE1D9929426C9FBFC06A72");
    }

    [Test]
    public void sound_scene_should_hold_fm_and_psg_channels_written_through_typed_calls()
    {
        // Arrange
        var writes = new List<GenesisPortWrite>();

        // Act
        var console = new ConsoleProgram().RunFrames(Program(), 2, target =>
        {
            target.Bus.PortWritten = writes.Add;
            target.EnableSound(_ => { });
        });

        // Assert
        writes.Should().HaveCount(7);
        console.Audio!.Scene.Fm.DacEnabled.Should().BeTrue();
        console.Audio.Scene.Fm.DacOutput.Should().Be(4096);
        console.Audio.Scene.Psg.State.Channels[0].Register.Should().Be(93);
        console.Audio.Scene.Psg.State.Channels[0].Amplitude.Should().Be(1766);
    }

    private byte[] Program()
    {
        return new VideoPortProgram()
            .Words(0x13FC, 0x0028, 0x00A0, 0x4000)
            .Words(0x13FC, 0x0001, 0x00A1, 0x1100, 0x13FC, 0x0001, 0x00A1, 0x1200)
            .Words(0x13FC, 0x002B, 0x00A0, 0x4000, 0x13FC, 0x0080, 0x00A0, 0x4001)
            .Words(0x207C, 0x00A0, 0x4000, 0x10BC, 0x002A, 0x13FC, 0x00C0, 0x00A0, 0x4001)
            .Words(0x13FC, 0x008D, 0x00C0, 0x0011, 0x13FC, 0x0005, 0x00C0, 0x0011, 0x13FC, 0x0092, 0x00C0, 0x0011)
            .Build();
    }
}
