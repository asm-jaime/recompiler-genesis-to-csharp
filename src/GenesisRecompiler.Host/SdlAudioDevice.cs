namespace GenesisRecompiler.Host;

public sealed class SdlAudioDevice(string? driver = null) : IAudioDevice
{
    private readonly Sdl sdlHelper = new();

    private uint device;

    public AudioDeviceFormat Open(AudioDeviceFormat requested)
    {
        if (driver is not null)
        {
            Sdl.SDL_SetHint("SDL_AUDIODRIVER", driver);
        }
        this.sdlHelper.Check(Sdl.SDL_InitSubSystem(Sdl.InitAudio), "SDL_InitSubSystem audio");
        var desired = new Sdl.AudioSpec
        {
            Frequency = requested.SampleRate,
            Format = Sdl.AudioSigned16LittleEndian,
            Channels = (byte)requested.Channels,
            Samples = 1024
        };
        device = Sdl.SDL_OpenAudioDevice(IntPtr.Zero, 0, ref desired, out var obtained, 0);
        if (device == 0)
        {
            throw new InvalidOperationException($"SDL_OpenAudioDevice: {this.sdlHelper.Error()}");
        }
        return new AudioDeviceFormat(obtained.Frequency, obtained.Channels, (obtained.Format == Sdl.AudioSigned16LittleEndian) switch
        {
            true => 16,
            _ => 0
        });
    }

    public unsafe void Queue(ReadOnlySpan<byte> pcm)
    {
        if (Sdl.SDL_GetAudioDeviceStatus(device) == Sdl.AudioStopped)
        {
            throw new AudioDeviceLostException(this.sdlHelper.Error());
        }
        fixed (byte* data = pcm)
            if (Sdl.SDL_QueueAudio(device, (IntPtr)data, (uint)pcm.Length) != 0)
            {
                throw new AudioDeviceLostException(this.sdlHelper.Error());
            }
    }

    public int QueuedBytes => (int)Sdl.SDL_GetQueuedAudioSize(device);

    public void SetPaused(bool paused) => Sdl.SDL_PauseAudioDevice(device, paused switch
    {
        true => 1,
        _ => 0
    });

    public void Close()
    {
        if (device == 0)
        {
            return;
        }
        Sdl.SDL_CloseAudioDevice(device);
        device = 0;
        Sdl.SDL_QuitSubSystem(Sdl.InitAudio);
    }
}
