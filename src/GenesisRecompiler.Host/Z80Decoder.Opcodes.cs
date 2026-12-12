namespace GenesisRecompiler.Host;

public sealed partial class Z80Decoder
{
    private readonly string[] registers = ["b", "c", "d", "e", "h", "l", "(hl)", "a"];
    private readonly string[] conditions = ["nz", "z", "nc", "c", "po", "pe", "p", "m"];
    private readonly string[] arithmetic = ["add a,", "adc a,", "sub ", "sbc a,", "and ", "xor ", "or ", "cp "];
    private readonly string[] accumulator = ["rlca", "rrca", "rla", "rra", "daa", "cpl", "scf", "ccf"];
    private readonly string[] shifts = ["rlc", "rrc", "rl", "rr", "sla", "sra", "sll", "srl"];
    private readonly string[] blocks =
    [
        "ldi", "cpi", "ini", "outi", "ldd", "cpd", "ind", "outd",
        "ldir", "cpir", "inir", "otir", "lddr", "cpdr", "indr", "otdr"
    ];

    private string Base(int opcode, string pointer)
    {
        var destination = opcode >> 3 & 7;
        var source = opcode & 7;
        var pair = destination >> 1;
        var alternate = (destination & 1) != 0;
        string[] pairs = ["bc", "de", pointer, "sp"];
        var stack = pair switch { 3 => "af", _ => pairs[pair] };

        string Register(int code, bool memory)
        {
            return code switch
            {
                4 when pointer != "hl" && memory is false => pointer + "h",
                5 when pointer != "hl" && memory is false => pointer + "l",
                6 when pointer != "hl" => $"({pointer}^)",
                _ => registers[code]
            };
        }

        if (opcode >= 0xC0)
        {
            return source switch
            {
                0 => $"ret {conditions[destination]}",
                1 when alternate is false => $"pop {stack}",
                1 => pair switch { 0 => "ret", 1 => "exx", 2 => $"jp ({pointer})", _ => $"ld sp,{pointer}" },
                2 => $"jp {conditions[destination]},@",
                3 => destination switch
                {
                    0 => "jp @", 2 => "out (#),a", 3 => "in a,(#)", 4 => $"ex (sp),{pointer}",
                    5 => "ex de,hl", 6 => "di", 7 => "ei", _ => ""
                },
                4 => $"call {conditions[destination]},@",
                5 when alternate is false => $"push {stack}",
                5 when pair == 0 => "call @",
                6 => arithmetic[destination] + "#",
                7 => $"rst {destination * 8}",
                _ => ""
            };
        }

        if (opcode >= 0x80)
        {
            return arithmetic[destination] + Register(source, false);
        }

        if (opcode >= 0x40)
        {
            return opcode switch
            {
                0x76 => "halt",
                _ => $"ld {Register(destination, source == 6)},{Register(source, destination == 6)}"
            };
        }

        return source switch
        {
            0 => destination switch
            {
                0 => "nop", 1 => "ex af,af'", 2 => "djnz ~", 3 => "jr ~", _ => $"jr {conditions[destination - 4]},~"
            },
            1 when alternate => $"add {pointer},{pairs[pair]}",
            1 => $"ld {pairs[pair]},@",
            2 => destination switch
            {
                0 => "ld (bc),a", 1 => "ld a,(bc)", 2 => "ld (de),a", 3 => "ld a,(de)",
                4 => $"ld (@),{pointer}", 5 => $"ld {pointer},(@)", 6 => "ld (@),a", _ => "ld a,(@)"
            },
            3 when alternate => $"dec {pairs[pair]}",
            3 => $"inc {pairs[pair]}",
            4 => $"inc {Register(destination, false)}",
            5 => $"dec {Register(destination, false)}",
            6 => $"ld {Register(destination, false)},#",
            _ => accumulator[destination]
        };
    }

    private string Bit(int opcode, string? pointer)
    {
        var operation = opcode >> 6;
        var bit = opcode >> 3 & 7;
        var register = opcode & 7;
        var operand = registers[register];
        if (pointer is not null)
        {
            operand = $"({pointer}^)";
            if (register != 6)
            {
                operand += operation switch
                {
                    1 => $".{register}",
                    _ => $",{registers[register]}"
                };
            }
        }

        return operation switch
        {
            0 => $"{shifts[bit]} {operand}",
            1 => $"bit {bit},{operand}",
            2 => $"res {bit},{operand}",
            _ => $"set {bit},{operand}"
        };
    }

    private string Extended(int opcode)
    {
        if ((opcode & 0xE4) == 0xA0)
        {
            return blocks[(opcode >> 1 & 12) | (opcode & 3)];
        }

        if ((opcode & 0xC0) != 0x40)
        {
            return $"nop.ed{opcode:x2}";
        }

        var register = opcode >> 3 & 7;
        var alternate = (register & 1) != 0;
        string[] pairs = ["bc", "de", "hl", "sp"];
        var pair = pairs[register >> 1];
        return (opcode & 7) switch
        {
            0 when register == 6 => "in (c)",
            0 => $"in {registers[register]},(c)",
            1 when register == 6 => "out (c),0",
            1 => $"out (c),{registers[register]}",
            2 when alternate => $"adc hl,{pair}",
            2 => $"sbc hl,{pair}",
            3 when alternate => $"ld {pair},(@)",
            3 => $"ld (@),{pair}",
            4 => "neg",
            5 when opcode == 0x4D => "reti",
            5 => "retn",
            6 => register switch { 2 or 6 => "im 1", 3 or 7 => "im 2", _ => "im 0" },
            _ => register switch
            {
                0 => "ld i,a", 1 => "ld r,a", 2 => "ld a,i", 3 => "ld a,r",
                4 => "rrd", 5 => "rld", _ => $"nop.ed{opcode:x2}"
            }
        };
    }
}
