# recompiler-genesis-to-csharp

Turns the 68000 program of a Sega Genesis / Mega Drive ROM into C# source that runs on GenesisRecompiler.Runtime.
The recompiled game is native C#: no emulator runs it.

Proof that recompiled code equals emulation: every SingleStepTests 68000 vector is decoded, written as C#, compiled
in memory and run; registers, status, program counter and memory must equal the vector's final state, or the run
refuses by name (exceptions, BCD, MOVEP and other instructions the runtime does not have yet).

    dotnet test --project tests/GenesisRecompiler.Tests

The test suite checks 20 vectors from each of the 127 instruction families (2540). The whole
SingleStepTests corpus (317,500 vectors, not in the repository) was also run once on 2026-12-05: every family
matches or refuses by name, after one fix (LEA/PEA with a short absolute address keep all 32 bits).

Generate a standalone project with your own ROM.

    dotnet run --project src/GenesisRecompiler.Cli -- GAME.bin OUT
    dotnet run -c Release --project OUT -- GAME.bin

Look in `OUT/Recompiled/Data/` for typed views over RAM fields and table records. The recompiler groups
related routines in `OUT/Recompiled/Behaviour/`. Unassigned routines stay in `RecompiledProgram.cs`.

`Recompiler.Core` runs independent analysis passes on the same decoded program. `GenesisPipeline` selects
the passes for fixed RAM, indexed tables and counted pointer loops. The [readable output guide](resources.howto/howto.readable-output.txt)
shows how to compare each pass with the baseline and explains the limits of automatic grouping.

Press F12 to save the graphics and channel sounds used so far to `resources/` next to the ROM.
Edit the [indexed PNGs](resources.howto/howto.change-png-resource.txt) or
[mono PCM16 WAVs](resources.howto/howto.change-wav-resource.txt), then restart to use the edits.
Pass `--original` before the ROM path to bypass both. A windowless `--script` run writes screenshots
and a stereo `sound.wav` mix.
