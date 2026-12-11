using FluentAssertions;
using GenesisRecompiler.Runtime;
using GenesisRecompiler.Runtime.Video;

namespace GenesisRecompiler.Tests;

public sealed class RecompiledVideoTests
{
    [Test]
    public void recompiled_machine_should_send_writes_at_the_video_ports_to_the_video_and_others_to_memory()
    {
        // Arrange
        var recorder = new RecordingVideo();
        var machine = new RecompiledMachine(new GenesisMemory(new byte[0x400], new byte[0x10000], recorder)) { Devices = recorder, Video = recorder };
        machine.DataRegisters[0] = 0x8000ABCD;
        machine.AddressRegisters[1] = 0xC00006;
        var statuses = new List<int>();

        // Act
        machine.SetVideoRegister(VideoRegister.ModeSet2, 0x64);
        statuses.Add(machine.Status & 0xF);
        machine.SetVideoAddress(VideoAccess.CramWrite, 0x0002);
        statuses.Add(machine.Status & 0xF);
        machine.WriteVideoData(RecompiledSize.Long, machine.Data(0));
        statuses.Add(machine.Status & 0xF);
        machine.SetVideoRegister(VideoRegister.AutoIncrement, 0x02, machine.Indirect(1));
        machine.WriteVideoData(RecompiledSize.Word, machine.Immediate(0), machine.Indirect(1));
        statuses.Add(machine.Status & 0xF);

        // Assert
        recorder.Writes.Should().Equal(
            "register ModeSet2=64", "address CramWrite 0002", "data Long 8000ABCD",
            "memory C00006 Word=8F02", "memory C00006 Word=0000");
        statuses.Should().Equal(8, 8, 8, 4);
    }

    private sealed class RecordingVideo : IRecompiledVideo, IRecompiledDevices
    {
        public List<string> Writes { get; } = [];

        public void SetVideoRegister(VideoRegister register, byte value)
        {
            Writes.Add($"register {register}={value:X2}");
        }

        public void SetVideoAddress(VideoAccess access, int address)
        {
            Writes.Add($"address {access} {address:X4}");
        }

        public void WriteVideoData(RecompiledSize size, uint value)
        {
            Writes.Add($"data {size} {value:X}");
        }

        public void Instruction(RecompiledMachine machine, uint address)
        {
        }

        public uint Read(RecompiledMachine machine, uint address, RecompiledSize size)
        {
            return 0;
        }

        public void Write(RecompiledMachine machine, uint address, RecompiledSize size, uint value)
        {
            Writes.Add($"memory {address:X6} {size}={value:X4}");
        }
    }
}
