using System.Runtime.InteropServices;

namespace GenesisRecompiler.Host;

public readonly record struct AudioDeviceFormat(int SampleRate, int Channels, int BitsPerSample);

public sealed class AudioDeviceLostException(string message) : Exception(message);

public interface IAudioDevice
{
    AudioDeviceFormat Open(AudioDeviceFormat requested);
    void Queue(ReadOnlySpan<byte> pcm);
    int QueuedBytes { get; }
    void SetPaused(bool paused);
    void Close();
}

public sealed class AudioOutput : IDisposable
{
    public static readonly AudioDeviceFormat GameFormat = new(44100, 2, 16);
    private readonly IAudioDevice device;
    private bool closed;

    public AudioOutput(IAudioDevice device)
    {
        this.device = device;
        var obtained = device.Open(GameFormat);
        if (obtained != GameFormat)
        {
            throw new NotSupportedException($"The audio device opened {obtained} instead of {GameFormat}.");
        }
        device.SetPaused(false);
    }

    public bool DeviceLost { get; private set; }
    public bool Paused { get; private set; }
    public long SubmittedSamples { get; private set; }
    public long DroppedSamples { get; private set; }
    public int Underruns { get; private set; }
    public int QueuedBytes => (DeviceLost || closed) switch
    {
        true => 0,
        _ => device.QueuedBytes
    };

    public void Submit(short[] block)
    {
        ArgumentNullException.ThrowIfNull(block);
        var samples = block.Length / GameFormat.Channels;
        if (DeviceLost || closed)
        {
            DroppedSamples += samples;
            return;
        }
        try
        {
            if ((Paused is false) && SubmittedSamples > 0 && device.QueuedBytes == 0)
            {
                Underruns++;
            }
            device.Queue(MemoryMarshal.AsBytes(block.AsSpan()));
            SubmittedSamples += samples;
        }
        catch (AudioDeviceLostException)
        {
            DeviceLost = true;
            DroppedSamples += samples;
        }
    }

    public void Pause() => SetPaused(true);

    public void Resume() => SetPaused(false);

    private void SetPaused(bool paused)
    {
        Paused = paused;
        if (DeviceLost || closed)
        {
            return;
        }
        try
        {
            device.SetPaused(paused);
        }
        catch (AudioDeviceLostException)
        {
            DeviceLost = true;
        }
    }

    public void Dispose()
    {
        if (closed)
        {
            return;
        }
        closed = true;
        device.Close();
    }
}
