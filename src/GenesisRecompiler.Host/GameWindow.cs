using System.Runtime.InteropServices;

namespace GenesisRecompiler.Host;

internal sealed class GameWindow : IDisposable
{
    private readonly Sdl sdlHelper = new();

    public const int Scale = 3;

    private readonly IntPtr _window;
    private readonly IntPtr _renderer;
    private readonly IntPtr _texture;
    private readonly int _frameWidth;
    private readonly int _frameHeight;
    private readonly FramePlacement placement;
    private byte[] _pixels = [];
    private bool _open = true;
    private readonly ApplicationControls controls;
    private readonly Dictionary<int, IntPtr> controllers = [];

    public GameWindow(string title, int frameWidth, int frameHeight, ApplicationControls? controls = null)
    {
        this.controls = controls ?? new ApplicationControls();
        _frameWidth = frameWidth;
        _frameHeight = frameHeight;
        placement = new FramePlacement(frameWidth, frameHeight);
        Sdl.SDL_SetHint("SDL_RENDER_SCALE_QUALITY", "0");
        Sdl.SDL_SetHint("SDL_VIDEO_X11_NET_WM_BYPASS_COMPOSITOR", "0");
        new Sdl().Check(Sdl.SDL_Init(Sdl.InitVideo | Sdl.InitGameController), "SDL_Init");
        _window = new Sdl().CheckPointer(
            Sdl.SDL_CreateWindow(
                title,
                Sdl.WindowPosCentered,
                Sdl.WindowPosCentered,
                frameWidth * Scale,
                frameHeight * Scale,
                Sdl.WindowShown | Sdl.WindowResizable),
            "SDL_CreateWindow");
        Sdl.SDL_RaiseWindow(_window);
        Sdl.SDL_SetWindowMinimumSize(_window, frameWidth, frameHeight);
        _renderer = new Sdl().CheckPointer(
            Sdl.SDL_CreateRenderer(_window, -1, Sdl.RendererSoftware),
            "SDL_CreateRenderer");
        _texture = new Sdl().CheckPointer(
            Sdl.SDL_CreateTexture(
                _renderer,
                Sdl.PixelFormatRgb24,
                Sdl.TextureAccessStreaming,
                frameWidth,
                frameHeight),
            "SDL_CreateTexture");
        for (var index = 0; index < Sdl.SDL_NumJoysticks(); index++)
        {
            OpenController(index);
        }
    }

    public string? FirstControllerName
    {
        get
        {
            foreach (var controller in controllers.Values)
            {
                return Marshal.PtrToStringUTF8(Sdl.SDL_GameControllerName(controller)) ?? "Gamepad";
            }

            return null;
        }
    }

    public bool PollControls()
    {
        while (Sdl.SDL_PollEvent(out var current) != 0)
        {
            Handle(current);
        }
        return _open;
    }

    public void Dispose()
    {
        foreach (var controller in controllers.Values)
        {
            Sdl.SDL_GameControllerClose(controller);
        }
        controllers.Clear();
        controls.LoseFocus();
        if (_texture != IntPtr.Zero)
        {
            Sdl.SDL_DestroyTexture(_texture);
        }

        if (_renderer != IntPtr.Zero)
        {
            Sdl.SDL_DestroyRenderer(_renderer);
        }

        if (_window != IntPtr.Zero)
        {
            Sdl.SDL_DestroyWindow(_window);
        }

        Sdl.SDL_Quit();
    }

    private bool Handle(Sdl.Event evt)
    {
        if (evt.Type == Sdl.QuitEvent || (evt.Type == Sdl.WindowEvent && evt.WindowEventId == Sdl.WindowEventClose))
        {
            _open = false;
            return false;
        }

        if (evt.Type is Sdl.KeyDownEvent or Sdl.KeyUpEvent)
        {
            controls.SetKey(evt.KeySym, evt.Type is Sdl.KeyDownEvent);
        }
        if (evt.Type is Sdl.ControllerButtonDownEvent or Sdl.ControllerButtonUpEvent)
        {
            controls.SetControllerButton(evt.ControllerWhich, evt.ControllerButton,
                evt.Type is Sdl.ControllerButtonDownEvent);
        }
        if (evt.Type is Sdl.ControllerAxisMotionEvent)
        {
            controls.SetControllerAxis(evt.ControllerWhich, evt.ControllerButton, evt.ControllerAxisValue);
        }
        if (evt.Type is Sdl.ControllerAddedEvent)
        {
            OpenController(evt.ControllerWhich);
        }
        if (evt.Type is Sdl.ControllerRemovedEvent)
        {
            controls.RemoveController(evt.ControllerWhich);
            if (controllers.Remove(evt.ControllerWhich, out var controller))
            {
                Sdl.SDL_GameControllerClose(controller);
            }
        }
        if (evt.Type is Sdl.WindowEvent && evt.WindowEventId is Sdl.WindowEventFocusLost)
        {
            controls.LoseFocus();
        }

        if (evt.Type == Sdl.WindowEvent && evt.WindowEventId is Sdl.WindowEventExposed or Sdl.WindowEventSizeChanged)
        {
            Blit();
            return true;
        }

        return false;
    }

    private void OpenController(int index)
    {
        if (Sdl.SDL_IsGameController(index) is 0)
        {
            return;
        }
        var controller = sdlHelper.CheckPointer(Sdl.SDL_GameControllerOpen(index), "SDL_GameControllerOpen");
        var instance = Sdl.SDL_JoystickInstanceID(Sdl.SDL_GameControllerGetJoystick(controller));
        if (controllers.TryAdd(instance, controller) is false)
        {
            Sdl.SDL_GameControllerClose(controller);
        }
    }

    public void Show(GenesisFrame frame)
    {
        Present(frame);
    }

    private void Present(GenesisFrame frame)
    {
        var rgb = frame.Rgb;
        if (_pixels.Length != rgb.Length)
        {
            _pixels = new byte[rgb.Length];
        }

        rgb.AsSpan().CopyTo(_pixels);
        Blit();
    }

    private void Blit()
    {
        if (_pixels.Length == 0)
        {
            return;
        }

        var pinned = GCHandle.Alloc(_pixels, GCHandleType.Pinned);
        try
        {
            this.sdlHelper.Check(
                Sdl.SDL_UpdateTexture(_texture, IntPtr.Zero, pinned.AddrOfPinnedObject(), _frameWidth * 3),
                "SDL_UpdateTexture");
        }
        finally
        {
            pinned.Free();
        }

        Sdl.SDL_GetRendererOutputSize(_renderer, out var outputWidth, out var outputHeight);
        var dst = placement.Fit(outputWidth, outputHeight);
        this.sdlHelper.Check(Sdl.SDL_SetRenderDrawColor(_renderer, 0, 0, 0, 255), "SDL_SetRenderDrawColor");
        this.sdlHelper.Check(Sdl.SDL_RenderClear(_renderer), "SDL_RenderClear");
        this.sdlHelper.Check(Sdl.SDL_RenderCopy(_renderer, _texture, IntPtr.Zero, ref dst), "SDL_RenderCopy");
        Sdl.SDL_RenderPresent(_renderer);
    }}
