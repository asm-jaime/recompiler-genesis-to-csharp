using System.Buffers.Binary;
using GenesisRecompiler.Reference;
using GenesisRecompiler.Comparator.Emulator.Z80;
using GenesisRegion = GenesisRecompiler.Runtime.Hardware.GenesisRegion;
using GenesisRegionReader = GenesisRecompiler.Runtime.Hardware.GenesisRegionReader;

namespace GenesisRecompiler.Comparator.Emulator;

public sealed class GenesisBus : IM68000Bus, IZ80Bus
{
    private readonly byte[] cartridge;
    private readonly byte[] ioRegisters = new byte[16];
    private uint z80Bank;
    private bool busRequested;
    private bool resetReleased;
    private bool soundBankReading;

    public GenesisBus(byte[] cartridge)
        : this(new GenesisCartridge(cartridge))
    {
    }

    public GenesisBus(GenesisCartridge cartridge)
    {
        this.cartridge = cartridge.Bytes;
        Region = new GenesisRegionReader().Read(this.cartridge);
        Vdp.LinesPerFrame = Region.LinesPerFrame;
        Vdp.ReadDmaWord = address => ReadWord(address, M68000AccessKind.Read, true);
        if (this.cartridge.Length >= 0x1BC && this.cartridge[0x1B0] == 'R' && this.cartridge[0x1B1] == 'A')
        {
            SramStart = BinaryPrimitives.ReadUInt32BigEndian(this.cartridge.AsSpan(0x1B4));
            SramEnd = BinaryPrimitives.ReadUInt32BigEndian(this.cartridge.AsSpan(0x1B8));
        }
    }

    internal byte[] Cartridge => cartridge;
    public GenesisRegion Region { get; }
    public byte[] Ram { get; } = new byte[65536];
    public byte[] Z80Ram { get; } = new byte[8192];
    public byte[] Sram { get; } = new byte[65536];
    public uint SramStart { get; }
    public uint SramEnd { get; }
    public GenesisVdp Vdp { get; } = new();
    public GenesisYm2612 Ym2612 { get; } = new();
    public GenesisPsg Psg { get; } = new();
    public GenesisPad FirstPad { get; } = new();
    public GenesisPad SecondPad { get; } = new();
    private bool soundWordWriting;

    public bool Z80Running => resetReleased && busRequested is false;
    public bool Z80ResetReleased => resetReleased;
    public bool Z80BusRequested => busRequested;
    public bool Z80WaitingForDma { get; set; }
    public Action? Z80Reset { get; set; }
    public Action? Z80Resumed { get; set; }
    public Action? SynchronizeZ80 { get; set; }
    public Action<int>? InterruptAcknowledged { get; set; }
    public long AdditionalMasterCycles { get; set; }
    public Action<GenesisPortWrite>? PortWritten { get; set; }
    public Action<GenesisPortWrite>? SoundWritten { get; set; }
    public Action<uint, ushort, long>? VdpPortWritten { get; set; }
    public Action<int>? MainBusWait { get; set; }
    public Func<ushort>? ReadPrefetchedWord { get; set; }
    public Action? HaltMainProcessor { get; set; }
    public long SoundMasterCycles { get; set; }
    public int SoundAccessCycles { get; set; }
    public long FrameStart { get; set; }
    public int InstructionMasterCycles { get; set; }

    public byte ReadByte(uint address, M68000AccessKind kind, bool supervisor)
    {
        address &= 0xFFFFFF;
        if (address < cartridge.Length)
        {
            return cartridge[address];
        }
        if (address >= 0xE00000)
        {
            return Ram[address & 0xFFFF];
        }
        if ((address & 0xFF0000) == (SramStart & 0xFF0000) && SramEnd > 0)
        {
            return Sram[address & 0xFFFF];
        }
        if (cartridge.Length is 0x200000 && address < 0x400000)
        {
            return cartridge[address & 0x1FFFFF];
        }
        if ((address & 0xFF0000) == 0xA00000)
        {
            if (busRequested && resetReleased)
            {
                AdditionalMasterCycles += 7;
                if ((address & 0x6000) == 0x4000)
                {
                    return Ym2612.ReadStatus((int)(address & 3), Vdp.MasterCycles);
                }
                return ReadMemory((ushort)(address & 0x7FFF));
            }
            if (soundBankReading is false && kind is M68000AccessKind.Read)
            {
                var prefetched = ReadPrefetchedWord?.Invoke() ?? 0;
                if ((address & 1) == 0)
                {
                    return (byte)(prefetched >> 8);
                }
                return (byte)prefetched;
            }
            return 0xFF;
        }
        if ((address & 0xFFFFE0) == 0xA10000)
        {
            return ReadIo((int)((address >> 1) & 0xF));
        }
        if ((address & 0xFFFF00) == 0xA11100)
        {
            if ((address & 1) == 0 && (busRequested is false || resetReleased is false))
            {
                return 1;
            }
            return 0;
        }
        if ((address & 0xE700E0) == 0xC00000)
        {
            var word = ReadWord(address & 0xFFFFFE, kind, supervisor);
            if ((address & 1) == 0)
            {
                return (byte)(word >> 8);
            }
            return (byte)word;
        }
        var bank = address >> 16;
        if (soundBankReading is false && kind is M68000AccessKind.Read && bank is >= 0x40 and < 0x80)
        {
            var prefetched = ReadPrefetchedWord?.Invoke() ?? 0;
            if ((address & 1) == 0)
            {
                return (byte)(prefetched >> 8);
            }
            return (byte)prefetched;
        }
        if (soundBankReading is false && kind is M68000AccessKind.Read &&
            bank is >= 0x80 and < 0xE0 and not (0xA0 or 0xA1 or 0xC0 or 0xC8 or 0xD0 or 0xD8))
        {
            HaltMainProcessor?.Invoke();
            var prefetched = ReadPrefetchedWord?.Invoke() ?? 0;
            if ((address & 1) == 0)
            {
                return (byte)(prefetched >> 8);
            }
            return (byte)prefetched;
        }
        return 0xFF;
    }

    public ushort ReadWord(uint address, M68000AccessKind kind, bool supervisor)
    {
        if ((address & 0xFFFF00) == 0xA11100)
        {
            var value = ReadPrefetchedWord?.Invoke() ?? 0;
            if (busRequested && resetReleased)
            {
                return (ushort)(value & 0xFEFF);
            }
            return (ushort)(value | 0x100);
        }
        if ((address & 0xFF0000) == 0xA00000)
        {
            return (ushort)(ReadByte(address, kind, supervisor) * 0x101);
        }
        if ((address & 0xE700E0) == 0xC00000)
        {
            return (address & 0x1C) switch
            {
                0 => Vdp.ReadData(),
                4 => (ushort)((Vdp.ReadStatus(InstructionMasterCycles) & 0x03FF) | ((ReadPrefetchedWord?.Invoke() ?? 0) & 0xFC00)),
                8 or 12 => Vdp.ReadCounter(),
                _ => 0
            };
        }
        return (ushort)((ReadByte(address, kind, supervisor) << 8) | ReadByte(address + 1, kind, supervisor));
    }

    public void WriteByte(uint address, byte value, M68000AccessKind kind, bool supervisor)
    {
        RejectUnobservedWrite(kind);
        address &= 0xFFFFFF;
        if (soundWordWriting is false)
        {
            ReportSoundWrite(address, 1, value);
        }
        if (address >= 0xE00000)
        {
            Ram[address & 0xFFFF] = value;
            return;
        }
        if ((address & 0xFF0000) == (SramStart & 0xFF0000) && SramEnd > 0)
        {
            Sram[address & 0xFFFF] = value;
            return;
        }
        if ((address & 0xFF0000) == 0xA00000)
        {
            if (busRequested && resetReleased)
            {
                AdditionalMasterCycles += 7;
                if ((address & 0x6000) == 0x4000)
                {
                    PortWritten?.Invoke(new GenesisPortWrite("YM", 0xA04000 | (address & 3), 1, value));
                    Ym2612.Write((int)(address & 3), value, Vdp.MasterCycles);
                    return;
                }
                WriteMemory((ushort)(address & 0x7FFF), value);
            }
            return;
        }
        if ((address & 0xFFFFE0) == 0xA10000)
        {
            WriteIo((int)((address >> 1) & 0xF), value);
            return;
        }
        if ((address & 0xFFFF00) == 0xA11100 && (address & 1) == 0)
        {
            SynchronizeZ80?.Invoke();
            if ((value & 1) == 0 && busRequested && resetReleased)
            {
                Z80Resumed?.Invoke();
            }
            busRequested = (value & 1) != 0;
            return;
        }
        if ((address & 0xFFFF00) == 0xA11200 && (address & 1) == 0)
        {
            SynchronizeZ80?.Invoke();
            var released = (value & 1) != 0;
            if (released && resetReleased is false)
            {
                Z80Reset?.Invoke();
                Ym2612.Reset(Vdp.MasterCycles);
                if (busRequested is false)
                {
                    Z80Resumed?.Invoke();
                }
            }
            else if (released is false)
            {
                Ym2612.Reset(Vdp.MasterCycles);
            }
            resetReleased = released;
            return;
        }
        if ((address & 0xE700E0) == 0xC00000)
        {
            if ((address & 0x1C) is 0x10 or 0x14)
            {
                if ((address & 1) != 0)
                {
                    PortWritten?.Invoke(new GenesisPortWrite("PSG", 0xC00011, 1, value));
                    Psg.Write(value);
                }
                return;
            }
            WriteWord(address & 0xFFFFFE, (ushort)(value * 0x101), kind, supervisor);
        }
    }

    public void WriteWord(uint address, ushort value, M68000AccessKind kind, bool supervisor)
    {
        RejectUnobservedWrite(kind);
        if (ReportSoundWrite(address & 0xFFFFFF, 2, value))
        {
            soundWordWriting = true;
            try
            {
                WriteWordBytes(address, value, kind, supervisor);
            }
            finally
            {
                soundWordWriting = false;
            }
            return;
        }
        if ((address & 0xE700E0) == 0xC00000)
        {
            VdpPortWritten?.Invoke(address, value, Vdp.MasterCycles);
            switch (address & 0x1C)
            {
                case 0:
                {
                    PortWritten?.Invoke(new GenesisPortWrite("VDP", address, 2, value));
                    Vdp.WriteData(value);
                    break;
                }
                case 4:
                {
                    PortWritten?.Invoke(new GenesisPortWrite("VDP", address, 2, value));
                    Vdp.WriteControl(value);
                    break;
                }
                case 0x10:
                case 0x14:
                {
                    PortWritten?.Invoke(new GenesisPortWrite("PSG", 0xC00011, 1, (byte)value));
                    Psg.Write((byte)value);
                    break;
                }
            }
            return;
        }
        WriteWordBytes(address, value, kind, supervisor);
    }

    private void WriteWordBytes(uint address, ushort value, M68000AccessKind kind, bool supervisor)
    {
        if ((address & 0xFF0000) == 0xA00000)
        {
            WriteByte(address, (byte)(value >> 8), kind, supervisor);
            return;
        }
        WriteByte(address, (byte)(value >> 8), kind, supervisor);
        WriteByte(address + 1, (byte)value, kind, supervisor);
    }

    private bool ReportSoundWrite(uint address, int width, ushort value)
    {
        var device = address switch
        {
            >= 0xA00000 and < 0xA02000 => "Z80 RAM",
            0xA11100 or 0xA11101 => "Z80 BUS",
            _ => ""
        };
        if (device == "")
        {
            return false;
        }
        SoundWritten?.Invoke(new GenesisPortWrite(device, address, width, value));
        return true;
    }

    public void ResetDevices()
    {
        resetReleased = false;
        busRequested = false;
        z80Bank = 0;
    }

    private void RejectUnobservedWrite(M68000AccessKind kind)
    {
        if (kind is M68000AccessKind.ReadModifyWrite)
        {
            throw new NotSupportedException("TAS memory writeback on the Genesis bus is not emulated");
        }
    }

    public void AcknowledgeInterrupt(int level)
    {
        InterruptAcknowledged?.Invoke(level);
    }

    public byte ReadMemory(ushort address)
    {
        if (address < 0x4000)
        {
            return Z80Ram[address & 0x1FFF];
        }
        if (address < 0x6000)
        {
            return Ym2612.ReadStatus(address & 3, FrameStart + SoundMasterCycles + SoundAccessCycles * 15L);
        }
        if (address >= 0x8000)
        {
            RequestMainBus();
            soundBankReading = true;
            try
            {
                return ReadByte(z80Bank | (uint)(address & 0x7FFF), M68000AccessKind.Read, true);
            }
            finally
            {
                soundBankReading = false;
            }
        }
        return 0;
    }

    public void WriteMemory(ushort address, byte value)
    {
        if (address < 0x4000)
        {
            Z80Ram[address & 0x1FFF] = value;
        }
        else if (address < 0x6000)
        {
            PortWritten?.Invoke(new GenesisPortWrite("YM", 0xA04000u | (uint)(address & 3), 1, value));
            Ym2612.Write(address & 3, value, FrameStart + SoundMasterCycles + SoundAccessCycles * 15L);
        }
        else if ((address & 0xFF00) == 0x6000)
        {
            z80Bank = ((z80Bank >> 1) | ((uint)(value & 1) << 23)) & 0xFF8000;
        }
        else if (address >= 0x8000)
        {
            RequestMainBus();
            WriteByte(z80Bank | (uint)(address & 0x7FFF), value, M68000AccessKind.Write, true);
        }
        else if ((address & 0xFF19) == 0x7F11)
        {
            RequestMainBus();
            PortWritten?.Invoke(new GenesisPortWrite("PSG", 0xC00011, 1, value));
            Psg.Write(value);
        }
    }

    private void RequestMainBus()
    {
        var requestCycles = FrameStart + SoundMasterCycles + SoundAccessCycles * 15L;
        if (requestCycles < Vdp.MainBusDmaEnd)
        {
            SoundMasterCycles += Vdp.MainBusDmaEnd - requestCycles;
            Z80WaitingForDma = Vdp.MainBusDmaActive;
        }
        MainBusWait?.Invoke((int)(((SoundMasterCycles + SoundAccessCycles * 15L) % 7 + 72) / 7 * 7));
        SoundMasterCycles += 45;
    }

    public byte ReadPort(ushort address) => 0xFF;
    public void WritePort(ushort address, byte value)
    {
    }
    public byte AcknowledgeInterrupt() => 0xFF;
    public void ReturnFromInterrupt()
    {
    }

    private byte ReadIo(int register)
    {
        return register switch
        {
            0 => Region.VersionRegister,
            1 => FirstPad.ReadData(),
            2 => SecondPad.ReadData(),
            3 => 0x3F,
            4 => FirstPad.Control,
            5 => SecondPad.Control,
            _ => ioRegisters[register]
        };
    }

    private void WriteIo(int register, byte value)
    {
        if (register is 1 or 2 or 4 or 5)
        {
            PortWritten?.Invoke(new GenesisPortWrite("PAD", 0xA10001u + (uint)register * 2, 1, value));
        }
        ioRegisters[register] = value;
        switch (register)
        {
            case 1:
            {
                FirstPad.WriteData(value);
                break;
            }
            case 2:
            {
                SecondPad.WriteData(value);
                break;
            }
            case 4:
            {
                FirstPad.WriteControl(value);
                break;
            }
            case 5:
            {
                SecondPad.WriteControl(value);
                break;
            }
        }
    }
}
