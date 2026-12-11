namespace GenesisRecompiler.Runtime.Video;

public sealed class VideoScene(VideoMemory memory)
{
    public VideoRegisters Registers { get; } = memory.Registers;
    public PaletteTable Palettes { get; } = new(memory);
    public PatternTable Patterns { get; } = new(memory);
    public NameTable PlaneA { get; } = new(memory, NameTableKind.PlaneA);
    public NameTable PlaneB { get; } = new(memory, NameTableKind.PlaneB);
    public NameTable Window { get; } = new(memory, NameTableKind.Window);
    public SpriteTable Sprites { get; } = new(memory);
    public HorizontalScrollTable HorizontalScroll { get; } = new(memory);
    public VerticalScrollTable VerticalScroll { get; } = new(memory);
}
