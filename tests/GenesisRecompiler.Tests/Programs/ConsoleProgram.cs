using GenesisRecompiler.Discovery;
using GenesisRecompiler.Runtime;
using GenesisRecompiler.Runtime.Hardware;
using GenesisRecompiler.Writing;

namespace GenesisRecompiler.Tests.Programs;

public sealed class ConsoleProgram
{
    public GenesisConsole RunFrames(byte[] rom, int frames, GenesisButtons buttons = GenesisButtons.None)
    {
        return RunFrames(rom, frames, _ => { }, buttons);
    }

    public GenesisConsole RunFrames(byte[] rom, int frames, Action<GenesisConsole> prepare, GenesisButtons buttons = GenesisButtons.None)
    {
        return RunFrames(rom, frames, prepare, _ => { }, buttons);
    }

    public GenesisConsole RunFrames(byte[] rom, int frames, Action<GenesisConsole> prepare, Action<GenesisConsole> frameCompleted, GenesisButtons buttons = GenesisButtons.None)
    {
        var source = new RoutineWriter().Write(new RoutineDiscovery().Discover(rom), "RecompiledProgram");
        var program = new InMemoryCompiler().Compile(source).GetType("RecompiledProgram")!;
        return RunFrames(rom, frames, machine => (IRecompiledProgram)Activator.CreateInstance(program, machine)!, prepare, frameCompleted, buttons);
    }

    public GenesisConsole RunFrames(byte[] rom, int frames, Func<RecompiledMachine, IRecompiledProgram> createProgram, Action<GenesisConsole> prepare,
        Action<GenesisConsole> frameCompleted, GenesisButtons buttons = GenesisButtons.None)
    {
        var console = new GenesisConsole(rom, createProgram);
        console.SetButtons(buttons, GenesisButtons.None);
        prepare(console);
        console.FrameCompleted = () =>
        {
            frameCompleted(console);
            if (console.Frames >= frames)
            {
                throw new OperationCanceledException();
            }
        };
        try
        {
            console.Run();
        }
        catch (OperationCanceledException)
        {
        }

        return console;
    }
}
