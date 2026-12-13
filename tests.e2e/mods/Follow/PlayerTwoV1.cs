using System.Buffers.Binary;
using System.Globalization;

public sealed class PlayerTwoV1
{
    private readonly int target;
    private readonly int position;
    private readonly int centre;

    public PlayerTwoV1(string profile)
    {
        if (profile.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            is not [var targetWord, var positionWord, var offset])
        {
            throw new FormatException("Expected target word, position word and centre offset");
        }

        target = WordOffset(targetWord);
        position = WordOffset(positionWord);
        centre = byte.Parse(offset, CultureInfo.InvariantCulture);
    }

    public string Choose(ReadOnlySpan<byte> ram)
    {
        var row = BinaryPrimitives.ReadUInt16BigEndian(ram[position..]);
        var goal = BinaryPrimitives.ReadUInt16BigEndian(ram[target..]);
        if (row == 0 && goal == 0)
        {
            return "None";
        }

        return (goal - row - centre) switch
        {
            < 0 => "Up",
            > 0 => "Down",
            _ => "None"
        };
    }

    private int WordOffset(string text)
    {
        var address = ushort.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        if (address % 2 != 0)
        {
            throw new FormatException("Expected an aligned word in work RAM");
        }
        return address;
    }
}
