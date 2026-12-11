namespace GenesisRecompiler.Runtime.Video;

public sealed class VideoPorts
{
    public const uint Data = 0xC00000;
    public const uint DataMirror = 0xC00002;
    public const uint Control = 0xC00004;
    public const uint ControlMirror = 0xC00006;
    public const uint Counter = 0xC00008;
    public const uint CounterMirror = 0xC0000A;
    public const uint CounterSecondMirror = 0xC0000C;
    public const uint CounterThirdMirror = 0xC0000E;
    public const uint Psg = 0xC00011;
}
