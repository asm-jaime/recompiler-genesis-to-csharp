namespace GenesisRecompiler.Runtime.Video;

public interface ILineRenderer
{
    int Width { get; }
    int Height { get; }
    byte[] Rgb { get; }
    void BeginFrame();
    void PrepareSprites(int line);
    void RenderLine(int line);
}
