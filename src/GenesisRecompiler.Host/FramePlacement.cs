namespace GenesisRecompiler.Host;

internal sealed class FramePlacement(int frameWidth, int frameHeight)
{
    public Sdl.Rect Fit(int windowWidth, int windowHeight)
    {
        var width = windowWidth;
        var height = (int)((long)frameHeight * windowWidth / frameWidth);
        if (height > windowHeight)
        {
            height = windowHeight;
            width = (int)((long)frameWidth * windowHeight / frameHeight);
        }

        return new Sdl.Rect
        {
            X = (windowWidth - width) / 2,
            Y = (windowHeight - height) / 2,
            W = width,
            H = height
        };
    }
}
