public sealed class PlayerTwoV1
{
    private int frame;

    public PlayerTwoV1(string profile)
    {
    }

    public string Choose(ReadOnlySpan<byte> ram)
    {
        frame++;
        return frame switch
        {
            >= 141 and < 159 => "Up",
            _ => "None"
        };
    }
}
