using System.Buffers.Binary;
using GenesisRecompiler.Runtime.Video;

namespace GenesisRecompiler.Runtime.Hardware;

public sealed class GenesisBus : IZ80Bus
{
    private const uint VersionRegister = 0xA10001;
    private readonly byte[] cartridge;
    private uint z80Bank;
    private bool busRequested;
    private bool resetReleased;
    private bool soundBankReading;
    private bool soundBankWriting;

    public GenesisBus(byte[] cartridge, VideoClock clock, IVideoPorts video)
        : this(new GenesisCartridge(cartridge), clock, video)
    {
    }

    public GenesisBus(GenesisCartridge cartridge, VideoClock clock, IVideoPorts video)
    {
        this.cartridge = cartridge.Bytes;
        Clock = clock;
        Video = video;
        Region = new GenesisRegionReader().Read(this.cartridge);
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
    public VideoClock Clock { get; }
    public IVideoPorts Video { get; internal set; }
    public SoundPortAdapter Sound { get; } = new();
    public ControllerPorts Controllers { get; } = new();
    private bool soundWordWriting;

    internal Z80Programs? Programs { get; set; }
    public bool Z80Running => resetReleased && busRequested is false;
    public bool Z80ResetReleased => resetReleased;
    public bool Z80BusRequested => busRequested;
    public Action? Z80Reset { get; set; }
    public Action? Z80Resumed { get; set; }
    public Action? SynchronizeZ80 { get; set; }
    public Action<int>? InterruptAcknowledged { get; set; }
    public long AdditionalMasterCycles { get; set; }

    public SoundWriteCounts SoundWrites { get; } = new();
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
                    return Sound.ReadStatus((int)(address & 3), Clock.MasterCycles);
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
        if (address is VersionRegister)
        {
            return Region.VersionRegister;
        }
        if (address is >= ControllerPorts.FirstRegister and < ControllerPorts.RegisterEnd)
        {
            return Controllers.Read(address);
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
                0 => Video.ReadData(),
                4 => (ushort)((Video.ReadStatus(InstructionMasterCycles) & 0x03FF) | ((ReadPrefetchedWord?.Invoke() ?? 0) & 0xFC00)),
                8 or 12 => Video.ReadCounter(),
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
                    WriteFm((int)(address & 3), value, false, Clock.MasterCycles);
                    return;
                }
                WriteSoundMemory((ushort)(address & 0x7FFF), value, false);
            }
            return;
        }
        if (address is >= ControllerPorts.FirstRegister and < ControllerPorts.RegisterEnd)
        {
            Controllers.Write(address, value);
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
                if (Programs is not null)
                {
                    Programs.Resets++;
                }
                Z80Reset?.Invoke();
                Sound.Reset(Clock.MasterCycles);
                if (busRequested is false)
                {
                    Z80Resumed?.Invoke();
                }
            }
            else if (released is false)
            {
                Sound.Reset(Clock.MasterCycles);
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
                    WritePsg(value, soundBankWriting);
                }
                return;
            }
            WriteWord(address & 0xFFFFFE, (ushort)(value * 0x101), kind, supervisor);
        }
    }

    internal void WriteMainFm(int port, byte value)
    {
        if (busRequested && resetReleased)
        {
            AdditionalMasterCycles += 7;
            SoundWrites.Typed++;
            WriteFm(port, value, false, Clock.MasterCycles);
        }
    }

    private void WriteFm(int port, byte value, bool fromSoundProcessor, long clock)
    {
        PortWritten?.Invoke(new GenesisPortWrite("YM", SoundPorts.FmAddress + (uint)port, 1, value));
        var samples = SoundWrites.SoundDac;
        SoundWrites.Fm(port, value, fromSoundProcessor);
        if (fromSoundProcessor)
        {
            Programs?.Access(port switch
            {
                0 or 2 => Z80Access.FmAddress,
                _ when samples != SoundWrites.SoundDac => Z80Access.Dac,
                _ => Z80Access.FmData
            });
        }
        Sound.WriteFm(port, value, clock);
    }

    internal void WritePsg(byte value, bool fromSoundProcessor)
    {
        PortWritten?.Invoke(new GenesisPortWrite("PSG", SoundPorts.Psg, 1, value));
        if (fromSoundProcessor)
        {
            Programs?.Access(Z80Access.Psg);
        }
        SoundWrites.Psg(fromSoundProcessor);
        Sound.WritePsg(value);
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
            VdpPortWritten?.Invoke(address, value, Clock.MasterCycles);
            switch (address & 0x1C)
            {
                case 0:
                {
                    PortWritten?.Invoke(new GenesisPortWrite("VDP", address, 2, value));
                    Video.WriteData(value);
                    break;
                }
                case 4:
                {
                    PortWritten?.Invoke(new GenesisPortWrite("VDP", address, 2, value));
                    Video.WriteControl(value);
                    break;
                }
                case 0x10:
                case 0x14:
                {
                    WritePsg((byte)value, soundBankWriting);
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
            throw new NotSupportedException("TAS memory writeback on the Genesis bus is not supported yet");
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
            return Sound.ReadStatus(address & 3, FrameStart + SoundMasterCycles + SoundAccessCycles * 15L);
        }
        if (address >= 0x8000)
        {
            RequestMainBus();
            Programs?.Access(Z80Access.BankRead);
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
        WriteSoundMemory(address, value, true);
    }

    private void WriteSoundMemory(ushort address, byte value, bool fromSoundProcessor)
    {
        if (address < 0x4000)
        {
            if (fromSoundProcessor is false)
            {
                SoundWrites.Z80Ram();
            }

            Programs?.Written(address & 0x1FFF, fromSoundProcessor);
            Z80Ram[address & 0x1FFF] = value;
        }
        else if (address < 0x6000)
        {
            WriteFm(address & 3, value, fromSoundProcessor, FrameStart + SoundMasterCycles + SoundAccessCycles * 15L);
        }
        else if ((address & 0xFF00) == 0x6000)
        {
            z80Bank = ((z80Bank >> 1) | ((uint)(value & 1) << 23)) & 0xFF8000;
        }
        else if (address >= 0x8000)
        {
            RequestMainBus();
            soundBankWriting = fromSoundProcessor;
            try
            {
                WriteByte(z80Bank | (uint)(address & 0x7FFF), value, M68000AccessKind.Write, true);
            }
            finally
            {
                soundBankWriting = false;
            }
        }
        else if ((address & 0xFF19) == 0x7F11)
        {
            RequestMainBus();
            WritePsg(value, fromSoundProcessor);
        }
    }

    private void RequestMainBus()
    {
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
}
