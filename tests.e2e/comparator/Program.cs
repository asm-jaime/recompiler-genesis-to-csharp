using GenesisRecompiler.Comparator;

if (args.Length != 3)
{
    Console.Error.WriteLine("""
        genesis-compare ROM_FILE SCRIPT_FILE OUTPUT_FOLDER
          recompiles the ROM in memory and runs the button script three ways, frame by frame: the recompiled C#,
          the reference interpreter in the same GenesisConsole (must be equal: RAM, VRAM, CRAM, VSRAM, VDP
          registers, picture, sound writes) and an independent emulator with real 68000 timing (differences are
          reported). Writes report.txt and side-by-side pictures (recompiled, emulator, red where they differ).
          Exit code 1 when the recompiled C# differs from the interpreter or a run crashes.
        """);
    return 2;
}

return new GameComparison().Run(File.ReadAllBytes(args[0]), File.ReadAllLines(args[1]), args[2]);
