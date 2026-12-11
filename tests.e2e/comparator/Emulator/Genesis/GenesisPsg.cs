namespace GenesisRecompiler.Comparator.Emulator;

public sealed class GenesisPsg
{
    private int selectedRegister;

    public ushort[] Registers { get; } = new ushort[8];

    public void Write(byte value)
    {
        if ((value & 0x80) != 0)
        {
            selectedRegister = (value >> 4) & 7;
            Registers[selectedRegister] = (ushort)((Registers[selectedRegister] & 0x3F0) | (value & 0xF));
        }
        else if ((selectedRegister & 1) == 0 && selectedRegister < 6)
        {
            Registers[selectedRegister] = (ushort)((Registers[selectedRegister] & 0xF) | ((value & 0x3F) << 4));
        }
        else
        {
            Registers[selectedRegister] = (ushort)(value & 0xF);
        }
    }
}
