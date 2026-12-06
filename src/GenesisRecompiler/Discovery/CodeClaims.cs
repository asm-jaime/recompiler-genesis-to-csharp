using GenesisRecompiler.Decoding;

namespace GenesisRecompiler.Discovery;

public enum ClaimState : byte
{
    Free,
    InstructionStart,
    InstructionRest,
    Data,
}

public sealed class CodeClaims(uint length)
{
    private readonly ClaimState[] states = new ClaimState[length];

    public void ClaimInstruction(Instruction instruction)
    {
        if (instruction.Address >= length)
        {
            return;
        }

        states[instruction.Address] = ClaimState.InstructionStart;
        for (var address = instruction.Address + 1; address < instruction.Next && address < length; address++)
        {
            if (states[address] != ClaimState.InstructionStart)
            {
                states[address] = ClaimState.InstructionRest;
            }
        }
    }

    public void ClaimData(uint start, uint byteCount)
    {
        for (var address = start; address < start + byteCount && address < length; address++)
        {
            if (states[address] == ClaimState.Free)
            {
                states[address] = ClaimState.Data;
            }
        }
    }

    public bool IsInstructionStart(uint address)
    {
        return address < length && states[address] == ClaimState.InstructionStart;
    }

    public bool IsCode(uint address)
    {
        return address < length && states[address] is ClaimState.InstructionStart or ClaimState.InstructionRest;
    }

    public bool IsFree(uint start, int byteCount)
    {
        if ((ulong)start + (ulong)byteCount > length)
        {
            return false;
        }

        for (var address = start; address < start + byteCount; address++)
        {
            if (states[address] != ClaimState.Free)
            {
                return false;
            }
        }

        return true;
    }
}
