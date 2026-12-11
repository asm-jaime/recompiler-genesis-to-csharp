using GenesisRecompiler.Runtime;
using GenesisRecompiler.Runtime.Hardware;

namespace GenesisRecompiler.Comparator;

public sealed class RuntimeRun(string name, byte[] rom, Func<RecompiledMachine, IRecompiledProgram> createProgram, FrameExchange exchange)
{
    private const int StackSize = 256 * 1024 * 1024;

    private readonly List<string> soundWrites = [];
    private Thread? thread;

    public string Name => name;

    public ConsoleState? Latest { get; private set; }

    public string? Failure { get; private set; }

    public void Start()
    {
        thread = new Thread(Run, StackSize);
        thread.Start();
    }

    public void Join()
    {
        thread?.Join();
    }

    private void Run()
    {
        var console = new GenesisConsole(rom, createProgram);
        console.Bus.PortWritten = write => soundWrites.Add($"{write.Device} {write.Address:X6}={write.Value:X2}");
        console.FrameCompleted = () =>
        {
            Latest = new ConsoleState(console, soundWrites);
            soundWrites.Clear();
            exchange.Arrive();
            if (exchange.Stopping)
            {
                throw new OperationCanceledException();
            }

            console.SetButtons(exchange.Held, GenesisButtons.None);
        };
        try
        {
            console.Run();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception failure)
        {
            Failure = $"{name} stopped at frame {console.Frames}: {failure.GetType().Name}: {failure.Message}";
        }
        finally
        {
            exchange.Leave();
        }
    }
}
