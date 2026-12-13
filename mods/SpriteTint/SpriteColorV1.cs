using System.Globalization;

public sealed class SpriteColorV1
{
    private readonly int firstTile;
    private readonly int lastTile;
    private readonly int palette;
    private readonly Dictionary<int, int> colors = [];

    public SpriteColorV1(string profile)
    {
        var fields = profile.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length < 4)
        {
            throw new FormatException("Expected first tile, last tile, palette line and RRGGBB=RRGGBB pairs");
        }

        firstTile = int.Parse(fields[0], CultureInfo.InvariantCulture);
        lastTile = int.Parse(fields[1], CultureInfo.InvariantCulture);
        palette = int.Parse(fields[2], CultureInfo.InvariantCulture);
        if (firstTile < 0 || lastTile < firstTile || lastTile > 2047 || palette is < 0 or > 3)
        {
            throw new FormatException("Invalid tile range or palette line");
        }

        foreach (var field in fields.Skip(3))
        {
            if (field.Split('=') is not [{ Length: 6 } source, { Length: 6 } replacement])
            {
                throw new FormatException($"Invalid color pair {field}");
            }
            colors.Add(Color(source), Color(replacement));
        }
    }

    public int Recolor(int tile, int paletteIndex, int rgb)
    {
        if (tile < firstTile || tile > lastTile || paletteIndex / 16 != palette)
        {
            return rgb;
        }

        return colors.GetValueOrDefault(rgb, rgb);
    }

    private int Color(string text)
    {
        return int.Parse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
    }
}
