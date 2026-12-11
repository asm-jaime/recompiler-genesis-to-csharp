using System.Runtime.InteropServices;

namespace GenesisRecompiler.Host;

internal sealed class Sdl
{
    public const uint InitVideo = 0x00000020;
    public const uint InitGameController = 0x00002000;
    public const uint InitAudio = 0x00000010;
    public const ushort AudioSigned16LittleEndian = 0x8010;
    public const int AudioStopped = 0;
    public const uint WindowPosCentered = 0x2FFF0000;
    public const uint WindowShown = 0x00000004;
    public const uint WindowResizable = 0x00000020;
    public const uint RendererSoftware = 0x00000001;
    public const uint PixelFormatRgb24 = 0x17101803;
    public const int TextureAccessStreaming = 1;
    public const uint QuitEvent = 0x100;
    public const uint WindowEvent = 0x200;
    public const uint KeyDownEvent = 0x300;
    public const uint KeyUpEvent = 0x301;
    public const uint ControllerAxisMotionEvent = 0x650;
    public const uint ControllerButtonDownEvent = 0x651;
    public const uint ControllerButtonUpEvent = 0x652;
    public const uint ControllerAddedEvent = 0x653;
    public const uint ControllerRemovedEvent = 0x654;
    public const byte WindowEventClose = 14;
    public const byte WindowEventExposed = 3;
    public const byte WindowEventSizeChanged = 6;
    public const byte WindowEventFocusLost = 13;
    public const int KeyUp = 82 | (1 << 30);
    public const int KeyDown = 81 | (1 << 30);
    public const int KeyLeft = 80 | (1 << 30);
    public const int KeyRight = 79 | (1 << 30);
    public const int KeyEscape = 27;
    public const int KeyF5 = 62 | (1 << 30);
    public const int KeyF6 = 63 | (1 << 30);
    public const int KeyF12 = 69 | (1 << 30);

    static Sdl()
    {
        NativeLibrary.SetDllImportResolver(typeof(Sdl).Assembly, (name, _, _) =>
        {
            if (name == "SDL2" && OperatingSystem.IsLinux())
            {
                return NativeLibrary.Load("/lib/x86_64-linux-gnu/libSDL2-2.0.so.0");
            }

            return IntPtr.Zero;
        });
    }

    public void Check(int result, string action)
    {
        if (result == 0)
        {
            return;
        }

        throw new InvalidOperationException($"{action}: {Error()}");
    }

    public IntPtr CheckPointer(IntPtr result, string action)
    {
        if (result != IntPtr.Zero)
        {
            return result;
        }

        throw new InvalidOperationException($"{action}: {Error()}");
    }

    public string Error() => Marshal.PtrToStringUTF8(SDL_GetError()) ?? string.Empty;

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern int SDL_Init(uint flags);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern void SDL_Quit();

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr SDL_GetError();

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    public static extern int SDL_SetHint(string name, string value);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    public static extern IntPtr SDL_CreateWindow(string title, uint x, uint y, int w, int h, uint flags);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern void SDL_DestroyWindow(IntPtr window);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern void SDL_RaiseWindow(IntPtr window);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern void SDL_SetWindowMinimumSize(IntPtr window, int w, int h);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern void SDL_GetWindowSize(IntPtr window, out int w, out int h);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr SDL_CreateRenderer(IntPtr window, int index, uint flags);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern void SDL_DestroyRenderer(IntPtr renderer);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern int SDL_GetRendererOutputSize(IntPtr renderer, out int w, out int h);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr SDL_CreateTexture(IntPtr renderer, uint format, int access, int w, int h);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern void SDL_DestroyTexture(IntPtr texture);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern int SDL_UpdateTexture(IntPtr texture, IntPtr rect, IntPtr pixels, int pitch);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern int SDL_SetRenderDrawColor(IntPtr renderer, byte r, byte g, byte b, byte a);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern int SDL_RenderClear(IntPtr renderer);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern int SDL_RenderCopy(IntPtr renderer, IntPtr texture, IntPtr src, ref Rect dst);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern void SDL_RenderPresent(IntPtr renderer);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern int SDL_PollEvent(out Event evt);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern int SDL_PushEvent(ref Event value);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr SDL_GetKeyName(int key);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    public static extern int SDL_GetKeyFromName(string name);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr SDL_GameControllerGetStringForButton(int button);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    public static extern int SDL_GameControllerGetButtonFromString(string name);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr SDL_GameControllerName(IntPtr controller);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern int SDL_NumJoysticks();

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern int SDL_IsGameController(int index);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr SDL_GameControllerOpen(int index);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr SDL_GameControllerGetJoystick(IntPtr controller);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern int SDL_JoystickInstanceID(IntPtr joystick);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern void SDL_GameControllerClose(IntPtr controller);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern void SDL_Delay(uint ms);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern int SDL_InitSubSystem(uint flags);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern void SDL_QuitSubSystem(uint flags);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern uint SDL_OpenAudioDevice(IntPtr device, int isCapture, ref AudioSpec desired, out AudioSpec obtained, int allowedChanges);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern int SDL_QueueAudio(uint device, IntPtr data, uint length);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern uint SDL_GetQueuedAudioSize(uint device);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern void SDL_PauseAudioDevice(uint device, int pauseOn);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern int SDL_GetAudioDeviceStatus(uint device);

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
    public static extern void SDL_CloseAudioDevice(uint device);

    [StructLayout(LayoutKind.Sequential)]
    public struct AudioSpec
    {
        public int Frequency;
        public ushort Format;
        public byte Channels;
        public byte Silence;
        public ushort Samples;
        public ushort Padding;
        public uint Size;
        public IntPtr Callback;
        public IntPtr UserData;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int X;
        public int Y;
        public int W;
        public int H;
    }

    [StructLayout(LayoutKind.Explicit, Size = 56)]
    public struct Event
    {
        [FieldOffset(0)]
        public uint Type;

        [FieldOffset(8)]
        public int ControllerWhich;

        [FieldOffset(12)]
        public byte ControllerButton;

        [FieldOffset(12)]
        public byte WindowEventId;

        [FieldOffset(13)]
        public byte KeyRepeat;

        [FieldOffset(16)]
        public short ControllerAxisValue;

        [FieldOffset(20)]
        public int KeySym;
    }
}
