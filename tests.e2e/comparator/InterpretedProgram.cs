using GenesisRecompiler.Reference;
using GenesisRecompiler.Runtime;

namespace GenesisRecompiler.Comparator;

public sealed class InterpretedProgram : IRecompiledProgram, IM68000Bus
{
    private const uint NeverStops = 0xFFFFFFFF;
    private const uint AddressMask = 0xFFFFFF;
    private const ushort SupervisorFlag = 0x2000;
    private const ushort ReturnFromException = 0x4E73;
    private const ushort ReturnFromSubroutine = 0x4E75;
    private const ushort ReturnAndRestore = 0x4E77;
    private const int RegisterCount = 19;
    private const int UserStackIndex = 15;
    private const int SupervisorStackIndex = 16;
    private const int StatusIndex = 17;
    private const int ProgramCounterIndex = 18;
    private const int MachineUserStackSlot = 16;
    private const int MachineStatusSlot = 17;

    private readonly RecompiledMachine machine;
    private readonly M68000Processor processor;
    private readonly uint[] stored = new uint[RegisterCount];
    private readonly uint[] current = new uint[RegisterCount];

    public InterpretedProgram(RecompiledMachine machine)
    {
        this.machine = machine;
        processor = new M68000Processor(this);
    }

    public void Run(uint address, uint stopAt)
    {
        Execute(address, stopAt, null);
    }

    public void Call(uint target)
    {
        Execute(target, NeverStops, machine.AddressRegisters[7]);
    }

    private void Execute(uint start, uint stopAt, uint? callerStack)
    {
        LoadProcessor(start);
        while (true)
        {
            var address = processor.ProgramCounter & AddressMask;
            if (address == stopAt)
            {
                return;
            }

            StoreMachine();
            var opcode = (ushort)machine.ReadMemory(address, RecompiledSize.Word);
            var returning = callerStack is not null && machine.AddressRegisters[7] == callerStack
                && opcode is ReturnFromException or ReturnFromSubroutine or ReturnAndRestore;
            machine.Instruction(address);
            if (MachineChanged())
            {
                LoadProcessor(address);
            }

            if (returning)
            {
                StoreMachine();
                Return(opcode);
                return;
            }

            processor.Step();
            if (processor.Halted)
            {
                throw new InvalidOperationException($"the reference interpreter halted at {address:X6}");
            }
        }
    }

    private void Return(ushort opcode)
    {
        switch (opcode)
        {
            case ReturnFromException:
                machine.ReturnFromException();
                break;
            case ReturnFromSubroutine:
                machine.Return();
                break;
            default:
                machine.ReturnAndRestoreConditionCodes();
                break;
        }
    }

    private void StoreMachine()
    {
        var registers = processor.Snapshot();
        registers.AsSpan(0, 8).CopyTo(machine.DataRegisters);
        registers.AsSpan(8, 7).CopyTo(machine.AddressRegisters);
        machine.Status = (ushort)registers[StatusIndex];
        if ((registers[StatusIndex] & SupervisorFlag) != 0)
        {
            machine.AddressRegisters[7] = registers[SupervisorStackIndex];
            machine.UserStackPointer = registers[UserStackIndex];
        }
        else
        {
            machine.AddressRegisters[7] = registers[UserStackIndex];
            machine.UserStackPointer = registers[SupervisorStackIndex];
        }

        Capture(stored);
    }

    private void Capture(uint[] registers)
    {
        machine.DataRegisters.CopyTo(registers, 0);
        machine.AddressRegisters.CopyTo(registers, 8);
        registers[MachineUserStackSlot] = machine.UserStackPointer;
        registers[MachineStatusSlot] = machine.Status;
    }

    private bool MachineChanged()
    {
        Capture(current);
        return current.AsSpan().SequenceEqual(stored) is false;
    }

    private void LoadProcessor(uint address)
    {
        var registers = new uint[RegisterCount];
        machine.DataRegisters.CopyTo(registers, 0);
        machine.AddressRegisters.AsSpan(0, 7).CopyTo(registers.AsSpan(8));
        if ((machine.Status & SupervisorFlag) != 0)
        {
            registers[SupervisorStackIndex] = machine.AddressRegisters[7];
            registers[UserStackIndex] = machine.UserStackPointer;
        }
        else
        {
            registers[UserStackIndex] = machine.AddressRegisters[7];
            registers[SupervisorStackIndex] = machine.UserStackPointer;
        }

        registers[StatusIndex] = machine.Status;
        registers[ProgramCounterIndex] = address + 4;
        processor.Load(registers, [(ushort)machine.ReadMemory(address, RecompiledSize.Word), (ushort)machine.ReadMemory(address + 2, RecompiledSize.Word)]);
    }

    public byte ReadByte(uint address, M68000AccessKind kind, bool supervisor)
    {
        return (byte)machine.Devices!.Read(machine, address & AddressMask, RecompiledSize.Byte);
    }

    public ushort ReadWord(uint address, M68000AccessKind kind, bool supervisor)
    {
        return (ushort)machine.Devices!.Read(machine, address & AddressMask, RecompiledSize.Word);
    }

    public void WriteByte(uint address, byte value, M68000AccessKind kind, bool supervisor)
    {
        machine.Devices!.Write(machine, address & AddressMask, RecompiledSize.Byte, value);
    }

    public void WriteWord(uint address, ushort value, M68000AccessKind kind, bool supervisor)
    {
        machine.Devices!.Write(machine, address & AddressMask, RecompiledSize.Word, value);
    }

    public void ResetDevices()
    {
    }

    public void AcknowledgeInterrupt(int level)
    {
    }
}
