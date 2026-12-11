namespace GenesisRecompiler.Runtime.Video;

public sealed class VideoClock
{
    public long MasterCycles { get; set; }
    public int Line { get; set; } = 192;
    public long LineStart { get; set; }
    public long FrameStart { get; set; }
    public int ActiveHeight { get; set; } = 192;
    public int LinesPerFrame { get; set; } = 262;
}
