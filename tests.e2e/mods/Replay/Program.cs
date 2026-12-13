using GenesisRecompiler.Comparator;
using GenesisRecompiler.Runtime.Hardware;

var rom = File.ReadAllBytes(args[0]);
var frames = File.ReadAllLines(args[1]);
var console = new GenesisConsole(rom, machine => new InterpretedProgram(machine));
var trace = new FrameTrace(console);
console.EnableSound(_ => { });
console.FrameCompleted = () =>
{
    var frame = (int)console.Frames;
    var actual = trace.Capture();
    if (actual != frames[frame - 1])
    {
        throw new InvalidDataException($"frame {frame} differs\n{frames[frame - 1]}\n{actual}");
    }

    if (frame == frames.Length)
    {
        throw new OperationCanceledException();
    }

    var next = frames[frame].Split(' ');
    console.SetButtons((GenesisButtons)byte.Parse(next[1]), (GenesisButtons)byte.Parse(next[2]));
};

try
{
    console.Run();
}
catch (OperationCanceledException) when (console.Frames == frames.Length)
{
    Console.WriteLine($"{args[1]} matched reference for {console.Frames} frames");
    return;
}
throw new InvalidDataException("replay ended early");
