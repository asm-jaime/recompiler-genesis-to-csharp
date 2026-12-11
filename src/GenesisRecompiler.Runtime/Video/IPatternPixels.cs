namespace GenesisRecompiler.Runtime.Video;

public interface IPatternPixels
{
    int Pixel(int tile, int column, int row);

    uint Row(int tile, int row);
}
