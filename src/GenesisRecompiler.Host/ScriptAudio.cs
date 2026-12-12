using GenesisRecompiler.Runtime.Hardware;

namespace GenesisRecompiler.Host;

internal sealed class ScriptAudio : IDisposable
{
    private readonly BinaryWriter writer;
    private int samples;

    public ScriptAudio(string folder)
    {
        Directory.CreateDirectory(folder);
        writer = new BinaryWriter(File.Create(Path.Combine(folder, "sound.wav")));
        new PcmWave().Header(writer, GenesisAudio.SampleRate, 2, 0);
    }

    public void Submit(short[] block)
    {
        foreach (var sample in block)
        {
            writer.Write(sample);
        }
        samples += block.Length;
    }

    public void Dispose()
    {
        using (writer)
        {
            writer.Seek(0, SeekOrigin.Begin);
            new PcmWave().Header(writer, GenesisAudio.SampleRate, 2, samples);
        }
    }
}
