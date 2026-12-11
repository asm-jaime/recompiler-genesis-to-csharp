using System.Security.Cryptography;
using FluentAssertions;
using GenesisRecompiler.Runtime.Hardware;
using GenesisRecompiler.Runtime.Video;

namespace GenesisRecompiler.Tests;

public sealed class VideoUploadTests
{
    [Test]
    public void video_uploads_should_name_a_rom_dma_by_source_address_and_length()
    {
        // Arrange
        var memory = new VideoMemory();
        var recorder = new VideoUploadRecorder(memory);
        IVideoPorts ports = new VideoPortAdapter(new VideoClock(), recorder, memory.Registers) { ReadDmaWord = address => (ushort)address };

        // Act
        foreach (var command in new ushort[] { 0x8114, 0x8F02, 0x9310, 0x9400, 0x9590, 0x960D, 0x9705, 0x4020, 0x0080 })
        {
            ports.WriteControl(command);
        }

        // Assert
        recorder.VramOrigin(0x20).Should().Be(new VideoOrigin("rom-0A1B20-0020", 0));
        recorder.VramOrigin(0x3F).Should().Be(new VideoOrigin("rom-0A1B20-0020", 31));
    }

    [Test]
    public void video_uploads_should_name_a_data_port_run_by_the_sha1_of_its_bytes_and_end_it_at_a_new_address()
    {
        // Arrange
        var memory = new VideoMemory();
        var recorder = new VideoUploadRecorder(memory);
        IVideoPorts ports = new VideoPortAdapter(new VideoClock(), recorder, memory.Registers);

        // Act
        foreach (var command in new ushort[] { 0x8104, 0x8F02, 0x4040, 0x0000 })
        {
            ports.WriteControl(command);
        }
        ports.WriteData(0x1234);
        ports.WriteData(0x5678);
        ports.WriteControl(0x4080);
        ports.WriteControl(0x0000);
        ports.WriteData(0x1234);

        // Assert
        var first = RamName(0x12, 0x34, 0x56, 0x78);
        recorder.VramOrigin(0x40).Should().Be(new VideoOrigin(first, 0));
        recorder.VramOrigin(0x43).Should().Be(new VideoOrigin(first, 3));
        recorder.VramOrigin(0x80).Should().Be(new VideoOrigin(RamName(0x12, 0x34), 0));
    }

    [Test]
    public void video_uploads_should_keep_the_origin_through_vram_copy_and_give_a_fill_its_own()
    {
        // Arrange
        var memory = new VideoMemory();
        var recorder = new VideoUploadRecorder(memory);
        IVideoPorts ports = new VideoPortAdapter(new VideoClock(), recorder, memory.Registers);
        foreach (var command in new ushort[] { 0x8114, 0x8F02, 0x4100, 0x0000 })
        {
            ports.WriteControl(command);
        }
        ports.WriteData(0xAABB);
        ports.WriteData(0xCCDD);

        // Act
        foreach (var command in new ushort[] { 0x8F01, 0x9304, 0x9400, 0x9500, 0x9601, 0x97C0, 0x0200, 0x00C0 })
        {
            ports.WriteControl(command);
        }
        foreach (var command in new ushort[] { 0x8F02, 0x9302, 0x9400, 0x9780, 0x4300, 0x0080 })
        {
            ports.WriteControl(command);
        }
        ports.WriteData(0x7700);

        // Assert
        var copied = RamName(0xAA, 0xBB, 0xCC, 0xDD);
        Enumerable.Range(0x200, 4).Select(memory.ReadVram).Should().Equal(0xAA, 0xBB, 0xCC, 0xDD);
        recorder.VramOrigin(0x200).Should().Be(new VideoOrigin(copied, 0));
        recorder.VramOrigin(0x202).Should().Be(new VideoOrigin(copied, 2));
        recorder.VramOrigin(0x300).Should().Be(new VideoOrigin(RamName(0x77, 0x00), 0));
        recorder.VramOrigin(0x303).Name.Should().Be("fill-77");
        memory.ReadVram(0x303).Should().Be(0x77);
    }

    private string RamName(params byte[] bytes)
    {
        return "ram-" + Convert.ToHexString(SHA1.HashData(bytes))[..8];
    }
}
