using FluentAssertions;
using GenesisRecompiler.Runtime.Hardware;
using GenesisRecompiler.Runtime.Video;
using GenesisRecompiler.Tests.Programs;

namespace GenesisRecompiler.Tests;

public sealed class VideoPortsTests
{
    [Test]
    public void video_ports_should_route_decoded_writes_to_video_memory()
    {
        // Arrange
        var memory = new VideoMemory();
        var recording = new RecordingVideoMemory(memory);
        IVideoPorts ports = new VideoPortAdapter(new VideoClock(), recording, memory.Registers);

        // Act
        ports.WriteControl(0x8114);
        ports.WriteControl(0x8F02);
        ports.WriteControl(0x5234);
        ports.WriteControl(0x0000);
        ports.WriteData(0xABCD);
        ports.WriteControl(0xC022);
        ports.WriteControl(0x0000);
        ports.WriteData(0x0EEE);
        ports.WriteControl(0x4004);
        ports.WriteControl(0x0010);
        ports.WriteData(0x0123);
        ports.WriteControl(0x9303);
        ports.WriteControl(0x9400);
        ports.WriteControl(0x9780);
        ports.WriteControl(0x6000);
        ports.WriteControl(0x0080);
        ports.WriteData(0x5A00);

        // Assert
        recording.Writes.Should().Equal(
            "register 1=14", "register 15=02",
            "VRAM 1234=AB", "VRAM 1235=CD",
            "CRAM 22=1FF",
            "VSRAM 04=123",
            "register 19=03", "register 20=00", "register 23=80",
            "VRAM 2000=5A", "VRAM 2001=00", "VRAM 2003=5A", "VRAM 2005=5A", "VRAM 2007=5A",
            "register 21=03", "register 22=00", "register 19=00", "register 20=00");
        Enumerable.Range(0x1234, 2).Select(memory.ReadVram).Should().Equal(0xAB, 0xCD);
    }

    [Test]
    public void video_ports_should_count_status_reads_counter_reads_and_control_writes_and_finish_a_dma_at_once()
    {
        // Arrange
        var clock = new VideoClock();
        var memory = new VideoMemory();
        var adapter = new VideoPortAdapter(clock, memory, memory.Registers) { ReadDmaWord = _ => 0x1111 };
        var counting = new CountingVideoPorts(adapter, clock);

        // Act
        counting.ReadStatus(0);
        counting.ReadStatus(0);
        counting.ReadCounter();
        foreach (var command in new ushort[] { 0x8114, 0x8F02, 0x9302, 0x9400, 0x9500, 0x9600, 0x9700, 0x4000, 0x0080 })
        {
            counting.WriteControl(command);
        }

        // Assert
        (counting.StatusReads, counting.CounterReads, counting.ControlWrites).Should().Be((2L, 1L, 9L));
        Enumerable.Range(0, 4).Select(memory.ReadVram).Should().Equal(0x11, 0x11, 0x11, 0x11);
        (memory.ReadRegister(19), memory.ReadRegister(20)).Should().Be(((byte)0, (byte)0));
    }

    [Test]
    public void video_port_adapter_should_set_registers_and_addresses_like_the_port_words()
    {
        // Arrange
        var portMemory = new VideoMemory();
        var typedMemory = new VideoMemory();
        var ports = new VideoPortAdapter(new VideoClock(), portMemory, portMemory.Registers);
        var typed = new VideoPortAdapter(new VideoClock(), typedMemory, typedMemory.Registers);

        // Act
        foreach (var word in new ushort[] { 0x8114, 0x8F02, 0x5234, 0x0000 })
        {
            ports.WriteControl(word);
        }

        typed.SetRegister(VideoRegister.ModeSet2, 0x14);
        typed.SetRegister(VideoRegister.AutoIncrement, 0x02);
        typed.SetAddress(VideoAccess.VramWrite, 0x1234);
        foreach (var adapter in new[] { ports, typed })
        {
            adapter.WriteData(0xABCD);
        }

        ports.WriteControl(0x8F04);
        typed.SetRegister(VideoRegister.AutoIncrement, 0x04);
        ports.WriteControl(0xC022);
        ports.WriteControl(0x0000);
        typed.SetAddress(VideoAccess.CramWrite, 0x0022);
        foreach (var adapter in new[] { ports, typed })
        {
            adapter.WriteData(0x0EEE);
            adapter.WriteControl(0x4100);
        }

        ports.WriteControl(0x8F02);
        typed.SetRegister(VideoRegister.AutoIncrement, 0x02);
        foreach (var adapter in new[] { ports, typed })
        {
            adapter.WriteData(0x2222);
        }

        foreach (var word in new ushort[] { 0x8114, 0x9303, 0x9400, 0x9780, 0x6000, 0x0080 })
        {
            ports.WriteControl(word);
        }

        typed.SetRegister(VideoRegister.ModeSet2, 0x14);
        typed.SetRegister(VideoRegister.DmaLengthLow, 0x03);
        typed.SetRegister(VideoRegister.DmaLengthHigh, 0x00);
        typed.SetRegister(VideoRegister.DmaSourceHigh, 0x80);
        typed.SetAddress(VideoAccess.VramDma, 0x2000);
        foreach (var adapter in new[] { ports, typed })
        {
            adapter.WriteData(0x5A00);
        }

        // Assert
        Enumerable.Range(0, 0x10000).Select(typedMemory.ReadVram).Should().Equal(Enumerable.Range(0, 0x10000).Select(portMemory.ReadVram));
        Enumerable.Range(0, 64).Select(index => typedMemory.ReadCram(index * 2)).Should().Equal(Enumerable.Range(0, 64).Select(index => portMemory.ReadCram(index * 2)));
        Enumerable.Range(0, 24).Select(typedMemory.ReadRegister).Should().Equal(Enumerable.Range(0, 24).Select(portMemory.ReadRegister));
        (typedMemory.ReadVram(0x1234), typedMemory.ReadCram(0x22), typedMemory.ReadVram(0x8100), typedMemory.ReadVram(0x2005)).Should().Be(((byte)0xAB, (ushort)0x1FF, (byte)0x22, (byte)0x5A));
    }
}
