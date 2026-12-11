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
    public void video_ports_should_count_status_reads_counter_reads_and_dma_waits()
    {
        // Arrange
        var clock = new VideoClock();
        var memory = new VideoMemory();
        var vdp = new GenesisVdp(clock, memory, memory.Registers) { ReadDmaWord = _ => 0x1111 };
        var counting = new CountingVideoPorts(vdp, vdp, clock);

        // Act
        counting.ReadStatus(0);
        counting.ReadStatus(0);
        counting.ReadCounter();
        foreach (var command in new ushort[] { 0x8114, 0x8F02, 0x9302, 0x9400, 0x9500, 0x9600, 0x9700, 0x4000, 0x0080 })
        {
            counting.WriteControl(command);
        }
        var resumed = counting.WaitForProcessor(10);
        counting.WaitForProcessor(100);

        // Assert
        (counting.StatusReads, counting.CounterReads, counting.ControlWrites).Should().Be((2L, 1L, 9L));
        (counting.ProcessorWaits, counting.ProcessorWaitCycles, resumed).Should().Be((1L, 72L, 82L));
        Enumerable.Range(0, 4).Select(memory.ReadVram).Should().Equal(0x11, 0x11, 0x11, 0x11);
    }
}
