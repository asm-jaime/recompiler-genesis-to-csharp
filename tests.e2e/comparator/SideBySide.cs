using GenesisRecompiler.Host;

namespace GenesisRecompiler.Comparator;

public sealed class SideBySide
{
    private const int Height = 224;
    private const int Gap = 8;
    private const int BytesPerPixel = 3;
    private const byte GapShade = 0x69;
    private const int DimDivider = 3;

    public void Write(byte[] leftRgb, int leftWidth, byte[] rightRgb, int rightWidth, string path)
    {
        var width = Math.Max(leftWidth, rightWidth);
        var totalWidth = width * 3 + Gap * 2;
        var rgb = new byte[totalWidth * Height * BytesPerPixel];
        Array.Fill(rgb, GapShade);
        for (var line = 0; line < Height; line++)
        {
            for (var column = 0; column < width; column++)
            {
                var left = Pixel(leftRgb, leftWidth, column, line);
                var right = Pixel(rightRgb, rightWidth, column, line);
                Put(rgb, totalWidth, column, line, left);
                Put(rgb, totalWidth, width + Gap + column, line, right);
                var difference = ((byte)(right.Red / DimDivider), (byte)(right.Green / DimDivider), (byte)(right.Blue / DimDivider));
                if (left != right)
                {
                    difference = (byte.MaxValue, 0, 0);
                }

                Put(rgb, totalWidth, (width + Gap) * 2 + column, line, difference);
            }
        }

        new PngWriter().Write(new GenesisFrame(totalWidth, Height, rgb), path);
    }

    public int DifferingPixels(byte[] leftRgb, int leftWidth, byte[] rightRgb, int rightWidth)
    {
        var width = Math.Max(leftWidth, rightWidth);
        var count = 0;
        for (var line = 0; line < Height; line++)
        {
            for (var column = 0; column < width; column++)
            {
                if (Pixel(leftRgb, leftWidth, column, line) != Pixel(rightRgb, rightWidth, column, line))
                {
                    count++;
                }
            }
        }

        return count;
    }

    private (byte Red, byte Green, byte Blue) Pixel(byte[] rgb, int width, int column, int line)
    {
        if (column >= width)
        {
            return (0, 0, 0);
        }

        var index = (line * width + column) * BytesPerPixel;
        return (rgb[index], rgb[index + 1], rgb[index + 2]);
    }

    private void Put(byte[] rgb, int width, int column, int line, (byte Red, byte Green, byte Blue) color)
    {
        var index = (line * width + column) * BytesPerPixel;
        rgb[index] = color.Red;
        rgb[index + 1] = color.Green;
        rgb[index + 2] = color.Blue;
    }
}
