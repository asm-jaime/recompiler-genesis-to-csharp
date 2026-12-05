# recompiler-genesis-to-csharp

Turns the 68000 program of a Sega Genesis / Mega Drive ROM into C# source that runs on GenesisRecompiler.Runtime.
The recompiled game is native C#: no emulator runs it.

Proof that recompiled code equals emulation: every SingleStepTests 68000 vector is decoded, written as C#, compiled
in memory and run; registers, status, program counter and memory must equal the vector's final state, or the run
refuses by name (exceptions, BCD, MOVEP and other instructions the runtime does not have yet).

    dotnet test tests/GenesisRecompiler.Tests

The test suite checks 20 vectors from each of the 127 instruction families (2540) in about 4 seconds. The whole
SingleStepTests corpus (317,500 vectors, not in the repository) was also run once on 2026-12-05: every family
matches or refuses by name, after one fix (LEA/PEA with a short absolute address keep all 32 bits).

Status: decoder, instruction writer and runtime instructions are proven per instruction. Routine discovery,
the routine writer, the Genesis hardware and the ROM-to-project command line come next.
