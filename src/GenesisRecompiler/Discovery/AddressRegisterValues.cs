using GenesisRecompiler.Decoding;

namespace GenesisRecompiler.Discovery;

public sealed class AddressRegisterValues
{
    private const int RegisterCount = 8;
    private const int FirstAddressRegisterBit = 8;

    private readonly uint?[] values;

    public AddressRegisterValues()
    {
        values = new uint?[RegisterCount];
    }

    private AddressRegisterValues(uint?[] values)
    {
        this.values = values;
    }

    public uint? Value(int register)
    {
        return values[register];
    }

    public AddressRegisterValues Copy()
    {
        return new AddressRegisterValues((uint?[])values.Clone());
    }

    public void Update(Instruction instruction, uint? loadedAddress)
    {
        Forget(instruction.Source);
        if (instruction.Operation is Operation.Exchange or Operation.Link or Operation.Unlink && instruction.Source is { Mode: AddressingMode.AddressRegister } changed)
        {
            values[changed.Register] = null;
        }

        if (instruction.Destination is { Mode: AddressingMode.AddressRegister } destination)
        {
            values[destination.Register] = loadedAddress;
            return;
        }

        Forget(instruction.Destination);
        if (instruction.Operation == Operation.MoveMultiple && instruction.Source is { Mode: AddressingMode.PostIncrement })
        {
            for (var register = 0; register < RegisterCount; register++)
            {
                if ((instruction.Data & (1 << (FirstAddressRegisterBit + register))) != 0)
                {
                    values[register] = null;
                }
            }
        }
    }

    private void Forget(Operand? operand)
    {
        if (operand is { Mode: AddressingMode.PostIncrement or AddressingMode.PreDecrement })
        {
            values[operand.Register] = null;
        }
    }
}
