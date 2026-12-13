using GenesisRecompiler.Decoding;

namespace GenesisRecompiler.Discovery;

internal readonly record struct TableAddress(uint Address, int Stride);

internal sealed class TableRegisters
{
    private const int AddressRegisterStart = 8;
    private const int StackRegister = 7;
    private const int MaximumStride = 4096;

    private readonly TableAddress?[] pointers = new TableAddress?[16];
    private readonly Scale?[] scales = new Scale?[8];
    private readonly Instruction?[] assignments = new Instruction?[8];
    private readonly StaticOperands operands = new();

    public TableAddress? ReturnValue => pointers[0];

    public TableAddress? Pointer(int register) => pointers[AddressRegisterStart + register];

    public int? Counter(int register, OperandSize size)
    {
        var assignment = assignments[register];
        if (assignment is null || assignment.Size < size)
        {
            return null;
        }

        var mask = size switch
        {
            OperandSize.Byte => 0xFFu,
            OperandSize.Word => 0xFFFFu,
            _ => uint.MaxValue
        };
        return assignment switch
        {
            { Operation: Operation.Clear } => 0,
            { Operation: Operation.MoveQuick or Operation.Move, Source.Mode: AddressingMode.Immediate } =>
                (int)(assignment.Source.Value & mask),
            _ => null
        };
    }

    public void Reset(TableAddress? result = null)
    {
        Array.Clear(pointers);
        Array.Clear(scales);
        Array.Clear(assignments);
        pointers[0] = result;
    }

    public TableAddress? Location(Operand operand)
    {
        if (operand.Mode == AddressingMode.ProgramIndexed)
        {
            return Indexed(operand.Value & RomImage.AddressMask, operand.IndexRegister, operand.LongIndex);
        }

        if (operand.Register == StackRegister)
        {
            return null;
        }

        var basis = pointers[AddressRegisterStart + operand.Register];
        return operand.Mode switch
        {
            AddressingMode.Indirect or AddressingMode.Displacement when operand.Displacement >= 0 => basis,
            AddressingMode.Indexed when basis is { Stride: 0 } pointer && operand.Displacement >= 0 =>
                Indexed(pointer.Address, operand.IndexRegister, operand.LongIndex),
            _ => null
        };
    }

    public void ForgetModifiedAddress(Operand? operand)
    {
        if (operand is { Mode: AddressingMode.PostIncrement or AddressingMode.PreDecrement })
        {
            pointers[AddressRegisterStart + operand.Register] = null;
        }
    }

    public void Update(Instruction instruction)
    {
        if (instruction.Destination is not { Mode: AddressingMode.AddressRegister or AddressingMode.DataRegister } destination ||
            instruction.Operation is Operation.Compare or Operation.CompareImmediate or Operation.CompareAddress or Operation.BitTest or Operation.Test)
        {
            return;
        }

        var index = Register(destination);
        var pointer = Result(instruction, index);
        if (destination.Mode == AddressingMode.DataRegister)
        {
            scales[index] = Scaling(instruction, index);
            assignments[index] = instruction;
        }

        pointers[index] = pointer;
    }

    private TableAddress? Result(Instruction instruction, int index)
    {
        var source = instruction.Source;
        switch (instruction.Operation)
        {
            case Operation.Move or Operation.MoveAddress when instruction.Size == OperandSize.Long:
                if (source is { Mode: AddressingMode.Immediate })
                {
                    return new TableAddress(source.Value & RomImage.AddressMask, 0);
                }

                if (source is { Mode: AddressingMode.DataRegister or AddressingMode.AddressRegister })
                {
                    return pointers[Register(source)];
                }

                break;
            case Operation.LoadEffectiveAddress:
                if (operands.Address(source) is uint address)
                {
                    return new TableAddress(address, 0);
                }

                if (source is { Displacement: 0 } or { Mode: AddressingMode.ProgramIndexed })
                {
                    return Location(source);
                }

                break;
            case Operation.AddAddress when source is { Mode: AddressingMode.DataRegister } && pointers[index] is { Stride: 0 } basis:
                return Indexed(basis.Address, source.Register, instruction.Size == OperandSize.Long);
            case Operation.AddImmediate or Operation.Add when instruction.Size == OperandSize.Long && source is { Mode: AddressingMode.Immediate }:
                return Indexed(source.Value & RomImage.AddressMask, index, true);
        }

        return null;
    }

    private TableAddress? Indexed(uint address, int index, bool longIndex)
    {
        if (index < scales.Length && scales[index] is { } scale && (scale.FullWidth || longIndex is false))
        {
            return new TableAddress(address, scale.Stride);
        }

        return null;
    }

    private Scale? Scaling(Instruction instruction, int index)
    {
        if (instruction.Size is not (OperandSize.Word or OperandSize.Long))
        {
            return null;
        }

        var source = instruction.Source;
        var fullWidth = instruction.Size == OperandSize.Long;
        if (instruction.Operation is Operation.MultiplySigned or Operation.MultiplyUnsigned &&
            source is { Mode: AddressingMode.Immediate, Value: > 0 and <= MaximumStride })
        {
            return new Scale((int)source.Value, true);
        }

        var previous = scales[index];
        var factor = instruction.Operation switch
        {
            Operation.Add when source == instruction.Destination => 2,
            Operation.LogicalShiftLeft or Operation.ArithmeticShiftLeft when source is { Mode: AddressingMode.Immediate } => 1 << (int)source.Value,
            _ => 0
        };
        var stride = factor * (previous?.Stride ?? 1);
        if (stride is > 0 and <= MaximumStride)
        {
            return new Scale(stride, fullWidth && previous is not { FullWidth: false });
        }

        return null;
    }

    private int Register(Operand operand)
    {
        if (operand.Mode == AddressingMode.AddressRegister)
        {
            return AddressRegisterStart + operand.Register;
        }

        return operand.Register;
    }

    private readonly record struct Scale(int Stride, bool FullWidth);
}
