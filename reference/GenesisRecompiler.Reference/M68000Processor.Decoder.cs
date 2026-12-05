namespace GenesisRecompiler.Reference;

public sealed partial class M68000Processor
{
    private readonly record struct OpcodeOperands(byte SourceMode, byte SourceRegister, byte DestinationMode,
        byte TargetRegister, byte Size, byte Group, byte Operation, byte Condition);

    private OpcodeOperands DecodeOperands(int instruction)
    {
        var group = instruction >> 12;
        var size = ((instruction >> 6) & 3) switch { 0 => 1, 1 => 2, _ => 4 };
        if (group is 1 or 2 or 3)
        {
            size = group switch { 1 => 1, 2 => 4, _ => 2 };
        }
        return new((byte)((instruction >> 3) & 7), (byte)(instruction & 7),
            (byte)((instruction >> 6) & 7), (byte)((instruction >> 9) & 7),
            (byte)size, (byte)group, (byte)((instruction >> 6) & 7), (byte)((instruction >> 8) & 15));
    }

    private enum OpcodeHandler
    {
        Immediate,
        MoveByte,
        MoveLong,
        MoveWord,
        Unary,
        Quick,
        Branch,
        MoveQuick,
        Or,
        Subtract,
        IllegalLineA,
        Compare,
        And,
        Add,
        Shift,
        Illegal,
        MovePeripheral,
        Bit,
        ImmediateStatus,
        ExtendArithmetic,
        DecimalArithmetic,
        ComparePostincrement,
        Exchange,
        AddressArithmetic,
        MultiplyDivide,
        Trap,
        MoveUserStack,
        Link,
        Unlink,
        SystemInstruction,
        Jump,
        LoadEffectiveAddress,
        Check,
        Swap,
        Extend,
        MoveMultiple,
        PushEffectiveAddress,
        MoveStatus,
        MoveData,
        MoveAddress,
        TestAndSet
    }

    private OpcodeHandler DecodeHandler(int instruction)
    {
        var group = instruction >> 12;
        if (group is 1 or 2 or 3)
        {
            var destinationMode = (instruction >> 6) & 7;
            if (destinationMode == 0)
            {
                return OpcodeHandler.MoveData;
            }
            if (destinationMode == 1)
            {
                return OpcodeHandler.MoveAddress;
            }
        }
        if (group == 0)
        {
            if ((instruction & 0xF138) == 0x0108)
            {
                return OpcodeHandler.MovePeripheral;
            }
            if ((instruction & 0xF100) == 0x0100 || (instruction & 0xFF00) == 0x0800)
            {
                return OpcodeHandler.Bit;
            }
            if ((instruction & 0x3F) == 0x3C && ((instruction >> 6) & 3) <= 1)
            {
                return OpcodeHandler.ImmediateStatus;
            }
        }
        if (group is 8 or 9 or 11 or 12 or 13)
        {
            if ((instruction & 0xF130) is 0x9100 or 0xD100 && (instruction & 0xC0) != 0xC0)
            {
                return OpcodeHandler.ExtendArithmetic;
            }
            if ((instruction & 0xF1F0) is 0x8100 or 0xC100)
            {
                return OpcodeHandler.DecimalArithmetic;
            }
            if ((instruction & 0xF138) == 0xB108 && (instruction & 0xC0) != 0xC0)
            {
                return OpcodeHandler.ComparePostincrement;
            }
            if (group == 12 && (instruction & 0xF1F8) is 0xC140 or 0xC148 or 0xC188)
            {
                return OpcodeHandler.Exchange;
            }
            if (((instruction >> 6) & 7) is 3 or 7)
            {
                if (group is 8 or 12)
                {
                    return OpcodeHandler.MultiplyDivide;
                }
                return OpcodeHandler.AddressArithmetic;
            }
        }
        if (group == 4)
        {
            if ((instruction & 0xFFF0) == 0x4E40)
            {
                return OpcodeHandler.Trap;
            }
            if ((instruction & 0xFFF0) == 0x4E60)
            {
                return OpcodeHandler.MoveUserStack;
            }
            if ((instruction & 0xFFF8) == 0x4E50)
            {
                return OpcodeHandler.Link;
            }
            if ((instruction & 0xFFF8) == 0x4E58)
            {
                return OpcodeHandler.Unlink;
            }
            if (instruction is >= 0x4E70 and <= 0x4E77)
            {
                return OpcodeHandler.SystemInstruction;
            }
            if ((instruction & 0xFFC0) is 0x4E80 or 0x4EC0)
            {
                return OpcodeHandler.Jump;
            }
            if ((instruction & 0xF1C0) == 0x41C0)
            {
                return OpcodeHandler.LoadEffectiveAddress;
            }
            if ((instruction & 0xF1C0) == 0x4180)
            {
                return OpcodeHandler.Check;
            }
            if ((instruction & 0xFFF8) == 0x4840)
            {
                return OpcodeHandler.Swap;
            }
            if ((instruction & 0xFFF8) is 0x4880 or 0x48C0)
            {
                return OpcodeHandler.Extend;
            }
            if ((instruction & 0xFB80) == 0x4880)
            {
                return OpcodeHandler.MoveMultiple;
            }
            if ((instruction & 0xFFC0) == 0x4840)
            {
                return OpcodeHandler.PushEffectiveAddress;
            }
            if ((instruction & 0xFFC0) is 0x40C0 or 0x44C0 or 0x46C0)
            {
                return OpcodeHandler.MoveStatus;
            }
            if (instruction == 0x4AFC)
            {
                return OpcodeHandler.Illegal;
            }
            if ((instruction & 0xFFC0) == 0x4AC0)
            {
                return OpcodeHandler.TestAndSet;
            }
        }
        return (OpcodeHandler)group;
    }

    private bool IsDataAddress(int mode, int register)
    {
        return mode is 0 or >= 2 and <= 6 || (mode == 7 && register <= 4);
    }

    private bool IsAlterableAddress(int mode, int register)
    {
        return mode is 0 or >= 2 and <= 6 || (mode == 7 && register <= 1);
    }

    private bool IsMemoryAddress(int mode, int register)
    {
        return mode is >= 2 and <= 6 || (mode == 7 && register <= 1);
    }

    private bool IsControlAddress(int mode, int register)
    {
        return mode is 2 or 5 or 6 || (mode == 7 && register <= 3);
    }

    private bool IsValidOpcode(int instruction)
    {
        var group = instruction >> 12;
        var mode = (instruction >> 3) & 7;
        var register = instruction & 7;
        var size = (instruction >> 6) & 3;
        var operation = (instruction >> 6) & 7;
        var dataAddress = IsDataAddress(mode, register);
        var alterable = IsAlterableAddress(mode, register);
        var memory = IsMemoryAddress(mode, register);
        var allAddress = dataAddress || mode == 1;
        switch (group)
        {
            case 0:
                if ((instruction & 0xF138) == 0x0108)
                {
                    return true;
                }
                if ((instruction & 0xF100) == 0x0100 || (instruction & 0xFF00) == 0x0800)
                {
                    if (size == 0)
                    {
                        return dataAddress;
                    }
                    return alterable;
                }
                if (instruction is 0x003C or 0x007C or 0x023C or 0x027C or 0x0A3C or 0x0A7C)
                {
                    return true;
                }
                return ((instruction >> 8) & 15) is 0 or 2 or 4 or 6 or 10 or 12 && size != 3 && alterable;
            case 1:
            case 2:
            case 3:
                var destinationMode = (instruction >> 6) & 7;
                var destinationRegister = (instruction >> 9) & 7;
                if (group == 1 && (mode == 1 || destinationMode == 1))
                {
                    return false;
                }
                return allAddress && (destinationMode == 1 || IsAlterableAddress(destinationMode, destinationRegister));
            case 4:
                if ((instruction & 0xF1C0) == 0x4180)
                {
                    return dataAddress;
                }
                if ((instruction & 0xF1C0) == 0x41C0)
                {
                    return IsControlAddress(mode, register);
                }
                if ((instruction & 0xFFC0) == 0x40C0)
                {
                    return alterable;
                }
                if ((instruction & 0xFFC0) is 0x44C0 or 0x46C0)
                {
                    return dataAddress;
                }
                if ((instruction & 0xFFF8) is 0x4840 or 0x4880 or 0x48C0)
                {
                    return true;
                }
                if ((instruction & 0xFFC0) == 0x4840)
                {
                    return IsControlAddress(mode, register);
                }
                if ((instruction & 0xFB80) == 0x4880)
                {
                    if ((instruction & 0x400) != 0)
                    {
                        return mode is 2 or 3 or 5 or 6 || (mode == 7 && register <= 3);
                    }
                    return mode is 2 or 4 or 5 or 6 || (mode == 7 && register <= 1);
                }
                if ((instruction & 0xFFC0) is 0x4800 or 0x4AC0)
                {
                    return alterable;
                }
                if ((instruction & 0xFF00) is 0x4000 or 0x4200 or 0x4400 or 0x4600 or 0x4A00)
                {
                    return size != 3 && alterable;
                }
                if ((instruction & 0xFFF0) is 0x4E40 or 0x4E60 || (instruction & 0xFFF8) is 0x4E50 or 0x4E58)
                {
                    return true;
                }
                if (instruction is 0x4E70 or 0x4E71 or 0x4E72 or 0x4E73 or 0x4E75 or 0x4E76 or 0x4E77)
                {
                    return true;
                }
                return (instruction & 0xFFC0) is 0x4E80 or 0x4EC0 && IsControlAddress(mode, register);
            case 5:
                if (size == 3)
                {
                    return mode == 1 || alterable;
                }
                return alterable || (mode == 1 && size != 0);
            case 6:
            case 10:
            case 15:
                return true;
            case 7:
                return (instruction & 0x100) == 0;
            case 8:
            case 12:
                if ((instruction & 0xF1F0) is 0x8100 or 0xC100 || (instruction & 0xF1F8) is 0xC140 or 0xC148 or 0xC188)
                {
                    return true;
                }
                if (operation is 3 or 7 || operation < 3)
                {
                    return dataAddress;
                }
                return memory;
            case 9:
            case 11:
            case 13:
                if (size != 3 && ((instruction & 0xF130) is 0x9100 or 0xD100 || (instruction & 0xF138) == 0xB108))
                {
                    return true;
                }
                if (operation is 3 or 7)
                {
                    return allAddress;
                }
                if (operation < 3)
                {
                    return dataAddress || (mode == 1 && size != 0);
                }
                if (group == 11)
                {
                    return alterable;
                }
                return memory;
            case 14:
                if (size != 3)
                {
                    return true;
                }
                return (instruction & 0x800) == 0 && memory;
            default:
                return false;
        }
    }
}
