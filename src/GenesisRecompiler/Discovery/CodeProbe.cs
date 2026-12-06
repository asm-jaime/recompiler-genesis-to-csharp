using GenesisRecompiler.Decoding;

namespace GenesisRecompiler.Discovery;

public sealed class CodeProbe(RomImage rom, InstructionDecoder decoder, CodeClaims claims, StaticOperands staticOperands)
{
    private const int MaximumInstructions = 4096;
    private const int TextLength = 8;
    private const ushort ZeroWord = 0x0000;

    private readonly Stack<uint> calls = new();

    public bool LooksLikeCode(uint start)
    {
        if (claims.IsOpenToGuess(start, 2) is false || LooksLikeText(start) || rom.ReadWord(start) == ZeroWord)
        {
            return false;
        }

        var pending = new Stack<uint>();
        var visited = new HashSet<uint>();
        var covered = new HashSet<uint>();
        calls.Clear();
        pending.Push(start);
        while (pending.Count > 0 || calls.Count > 0)
        {
            if (pending.Count == 0)
            {
                pending.Push(calls.Pop());
            }

            var address = pending.Pop();
            while (true)
            {
                if (covered.Contains(address))
                {
                    return false;
                }

                if (visited.Contains(address) || (address != start && claims.IsInstructionStart(address)))
                {
                    break;
                }

                if (rom.IsCodeAddress(address) is false || visited.Count >= MaximumInstructions)
                {
                    return false;
                }

                var instruction = decoder.Decode(rom, address);
                if (claims.IsOpenToGuess(address, instruction.Length) is false)
                {
                    return false;
                }

                visited.Add(address);
                for (var inside = address + 2; inside < instruction.Next; inside += 2)
                {
                    if (visited.Contains(inside))
                    {
                        return false;
                    }

                    covered.Add(inside);
                }

                var step = Step(instruction);
                if (step is ProbeStep.Reject)
                {
                    return false;
                }

                if (step is ProbeStep.Branch or ProbeStep.BranchAndContinue)
                {
                    pending.Push(instruction.Target & RomImage.AddressMask);
                }

                if (step is ProbeStep.Jump)
                {
                    var target = staticOperands.Address(instruction.Source);
                    if (target is not null && rom.IsCallableAddress(target.Value) is false)
                    {
                        return false;
                    }

                    if (target is not null && rom.IsCodeAddress(target.Value))
                    {
                        pending.Push(target.Value);
                    }
                }

                if (step is ProbeStep.Stop or ProbeStep.Branch or ProbeStep.Jump)
                {
                    break;
                }

                address = instruction.Next;
            }
        }

        return true;
    }

    private bool LooksLikeText(uint start)
    {
        if (rom.Contains(start, TextLength) is false)
        {
            return false;
        }

        for (var offset = 0u; offset < TextLength; offset += 2)
        {
            var word = rom.ReadWord(start + offset);
            if (IsPrintable(word >> 8) is false || IsPrintable(word & 0xFF) is false)
            {
                return false;
            }
        }

        return true;
    }

    private bool IsPrintable(int character)
    {
        return character >= 0x20 && character < 0x7F;
    }

    private ProbeStep Step(Instruction instruction)
    {
        return instruction.Operation switch
        {
            Operation.Illegal or Operation.LineA or Operation.LineF => ProbeStep.Reject,
            Operation.Return or Operation.ReturnFromException or Operation.ReturnAndRestore => ProbeStep.Stop,
            Operation.Branch when instruction.Condition == Condition.True => ProbeStep.Branch,
            Operation.Branch or Operation.DecrementAndBranch => ProbeStep.BranchAndContinue,
            Operation.BranchToSubroutine => CallStep(instruction.Target & RomImage.AddressMask),
            Operation.JumpToSubroutine => StaticCallStep(instruction),
            Operation.Jump => ProbeStep.Jump,
            _ => ProbeStep.Continue
        };
    }

    private ProbeStep StaticCallStep(Instruction instruction)
    {
        var target = staticOperands.Address(instruction.Source);
        if (target is null)
        {
            return ProbeStep.Continue;
        }

        return CallStep(target.Value);
    }

    private ProbeStep CallStep(uint target)
    {
        if (rom.IsCallableAddress(target) is false)
        {
            return ProbeStep.Reject;
        }

        if (rom.IsCodeAddress(target))
        {
            calls.Push(target);
        }

        return ProbeStep.Continue;
    }

    private enum ProbeStep
    {
        Continue,
        Stop,
        Branch,
        BranchAndContinue,
        Jump,
        Reject,
    }
}
