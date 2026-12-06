using GenesisRecompiler.Runtime.Hardware;

namespace GenesisRecompiler.Host;

internal sealed class ButtonScript
{
    private const int DefaultHoldFrames = 6;
    private const int DefaultFramesAfter = 20;

    private readonly Queue<ButtonScriptStep> steps;
    private GenesisButtons held = GenesisButtons.None;
    private long releaseFrame = -1;
    private long nextStepFrame;

    public ButtonScript(IEnumerable<string> lines)
    {
        steps = new Queue<ButtonScriptStep>(lines
            .Select((line, index) => (Text: line.Trim(), Number: index + 1))
            .Where(line => line.Text.Length > 0 && line.Text.StartsWith('#') is false)
            .Select(line => Read(line.Text, line.Number)));
    }

    public ButtonScriptFrame Advance(long frame)
    {
        if (releaseFrame >= 0 && frame >= releaseFrame)
        {
            held = GenesisButtons.None;
            releaseFrame = -1;
        }

        var shots = new List<string>();
        while (releaseFrame < 0 && frame >= nextStepFrame && steps.Count > 0)
        {
            switch (steps.Dequeue())
            {
                case WaitStep wait:
                    nextStepFrame = frame + wait.Frames;
                    break;
                case ShotStep shot:
                    shots.Add(shot.Name);
                    break;
                case PressStep press:
                    held = press.Buttons;
                    releaseFrame = frame + press.HoldFrames;
                    nextStepFrame = releaseFrame + press.FramesAfter;
                    break;
            }
        }

        var finished = steps.Count == 0 && releaseFrame < 0 && frame >= nextStepFrame;
        return new ButtonScriptFrame(held, shots, finished);
    }

    private ButtonScriptStep Read(string line, int number)
    {
        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words switch
        {
            ["wait", var frames] when int.TryParse(frames, out var count) => new WaitStep(count),
            ["shot", var name] => new ShotStep(name),
            ["press", var buttons] => new PressStep(Buttons(buttons, line, number), DefaultHoldFrames, DefaultFramesAfter),
            ["press", var buttons, var hold] when int.TryParse(hold, out var holdFrames) =>
                new PressStep(Buttons(buttons, line, number), holdFrames, DefaultFramesAfter),
            ["press", var buttons, var hold, var after] when int.TryParse(hold, out var holdFrames) && int.TryParse(after, out var framesAfter) =>
                new PressStep(Buttons(buttons, line, number), holdFrames, framesAfter),
            _ => throw Unreadable(line, number)
        };
    }

    private GenesisButtons Buttons(string names, string line, int number)
    {
        var buttons = GenesisButtons.None;
        foreach (var name in names.Split('+'))
        {
            if (Enum.TryParse<GenesisButtons>(name, true, out var button) is false || button is GenesisButtons.None)
            {
                throw Unreadable(line, number);
            }

            buttons |= button;
        }

        return buttons;
    }

    private FormatException Unreadable(string line, int number)
    {
        return new FormatException($"button script line {number}: \"{line}\"; steps are: wait FRAMES, shot NAME, press BUTTON[+BUTTON] [HOLD_FRAMES] [FRAMES_AFTER]");
    }

    private abstract record ButtonScriptStep;

    private sealed record WaitStep(int Frames) : ButtonScriptStep;

    private sealed record ShotStep(string Name) : ButtonScriptStep;

    private sealed record PressStep(GenesisButtons Buttons, int HoldFrames, int FramesAfter) : ButtonScriptStep;
}

internal sealed record ButtonScriptFrame(GenesisButtons Held, IReadOnlyList<string> Shots, bool Finished);
