using GenesisRecompiler.Runtime.Video;

namespace GenesisRecompiler.Runtime.Hardware;

public sealed class ComparingRenderer : ILineRenderer
{
    private readonly GenesisConsole console;
    private readonly ILineRenderer expected;
    private readonly ILineRenderer actual;

    public ComparingRenderer(GenesisConsole console, ILineRenderer expected, ILineRenderer actual)
    {
        this.console = console;
        this.expected = expected;
        this.actual = actual;
        console.VideoMemory.RegisterWritten += RegisterWritten;
    }

    public int Width => actual.Width;
    public int Height => actual.Height;
    public byte[] Rgb => actual.Rgb;
    public long ComparedLines { get; private set; }

    public void BeginFrame()
    {
        expected.BeginFrame();
        actual.BeginFrame();
    }

    public void PrepareSprites(int line)
    {
        expected.PrepareSprites(line);
        actual.PrepareSprites(line);
    }

    public void RenderLine(int line)
    {
        expected.RenderLine(line);
        actual.RenderLine(line);
        Compare(line);
    }

    private void RegisterWritten(int register, byte previous)
    {
        var line = console.Clock.Line;
        if (line < console.Clock.ActiveHeight && line < Height)
        {
            Compare(line);
        }
    }

    private void Compare(int line)
    {
        if (expected.Width != actual.Width)
        {
            throw new InvalidOperationException($"Renderers differ at frame {console.Frames}, line {line}: width {expected.Width} and {actual.Width}; registers {RegisterFile()}");
        }
        var start = line * Width * 3;
        for (var column = 0; column < Width; column++)
        {
            var expectedColor = Color(expected.Rgb, start + column * 3);
            var actualColor = Color(actual.Rgb, start + column * 3);
            if (expectedColor != actualColor)
            {
                throw new InvalidOperationException($"Renderers differ at frame {console.Frames}, line {line}, column {column}: GenesisRenderer {expectedColor:X6}, SceneRenderer {actualColor:X6}; registers {RegisterFile()}");
            }
        }
        ComparedLines++;
    }

    private int Color(byte[] rgb, int offset)
    {
        return (rgb[offset] << 16) | (rgb[offset + 1] << 8) | rgb[offset + 2];
    }

    private string RegisterFile()
    {
        var registers = console.VideoMemory.Registers;
        return string.Join(" ", Enumerable.Range(0, registers.Count).Select(register => $"{registers[register]:X2}"));
    }
}
