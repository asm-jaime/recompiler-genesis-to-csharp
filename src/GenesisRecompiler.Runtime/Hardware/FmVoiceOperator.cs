namespace GenesisRecompiler.Runtime.Hardware;

public sealed class FmVoiceOperator
{
    private static readonly IReadOnlyList<uint> sineTable = Array.AsReadOnly(new FmVoiceOperator().BuildSineTable());
    private static readonly IReadOnlyList<int> attenuationTable = Array.AsReadOnly(new FmVoiceOperator().BuildAttenuationTable());

    public IReadOnlyList<uint> SineTable => sineTable;
    public IReadOnlyList<int> AttenuationTable => attenuationTable;

    public int Calculate(uint phase, uint envelope, uint modulation, uint outputMask, bool feedback)
    {
        if (envelope >= 832)
        {
            return 0;
        }
        var index = unchecked((phase >> 10) + (feedback switch
        {
            true => modulation,
            _ => modulation >> 1
        })) & 1023;
        var attenuation = (envelope << 3) + SineTable[(int)index];
        return (attenuation >= AttenuationTable.Count) switch
        {
            true => 0,
            _ => unchecked(AttenuationTable[(int)attenuation] & (int)outputMask)
        };
    }

    private int[] BuildAttenuationTable()
    {
        var table = new int[6656];
        for (var index = 0; index < 256; index++)
        {
            var magnitude = (int)Math.Floor(65536 / Math.Pow(2, (index + 1) / 256.0));
            magnitude >>= 4;
            magnitude = ((magnitude >> 1) + (magnitude & 1)) << 2;
            for (var shift = 0; shift < 13; shift++)
            {
                var position = index * 2 + shift * 512;
                table[position] = magnitude >> shift;
                table[position + 1] = -table[position];
            }
        }
        return table;
    }

    private uint[] BuildSineTable()
    {
        var table = new uint[1024];
        for (var index = 0; index < table.Length; index++)
        {
            var sine = Math.Sin((index * 2 + 1) * Math.PI / 1024);
            var logarithm = 8 * Math.Log(1 / Math.Abs(sine)) / Math.Log(2);
            var magnitude = (int)(2 * logarithm / (0.125 / 4));
            magnitude = (magnitude >> 1) + (magnitude & 1);
            table[index] = (uint)(magnitude * 2 + (sine switch
            {
                >= 0 => 0,
                _ => 1
            }));
        }
        return table;
    }
}
