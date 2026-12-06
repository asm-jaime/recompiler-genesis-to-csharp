namespace GenesisRecompiler.Host;

public sealed class GenesisFrame(int width, int height, byte[] rgb)
{
    public int Width => width;

    public int Height => height;

    public byte[] Rgb => rgb;
}
