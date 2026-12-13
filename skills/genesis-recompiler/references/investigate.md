# Trace a field

Use the ROM matching the SHA-1 in Program.cs. These commands produce JSON without writing a game. Substitute a field address from the first report and an entry from a matching site.

```sh
genesis-recompile analyze rom.bin
genesis-recompile find-readers rom.bin FF1002
genesis-recompile find-writers rom.bin FF1002
genesis-recompile inspect-routine rom.bin 000240
```

Addresses on the command line are hexadecimal. The query matches a field's exact 24-bit start. For a strided group it means a field in record zero. An indexed access can reach different records at run time. Instruction operands and addresses inside the decoded instruction array are JSON numbers in decimal.

Open `Recompiled/Data/VIEW.cs` and the returned method under `Recompiled/Behaviour/`. For example, `Ram1000Operations.Routine000240` is in Ram1000Operations.cs. A method using several views can live in SharedOperations.cs. Ungrouped routines live in RecompiledProgram.cs. Find the instruction site by its hexadecimal machine.Instruction call without leading zeros. An access can both read and write.

An empty list means no matching grouped access. Search for raw absolute operands including their low 24 bits, and follow registers and indirect pointers. Check aliases, width, signed comparisons, record stride, reset code and changes of mode. No source checkout is required. A group alone establishes neither meaning nor actor ownership.

For a proposed game rule, compare two controlled situations, predict a value and a branch before editing, then verify those predictions on replay. Keep the initial state and inputs identical for the intervention. If a needed callback is absent, explain the limitation. For a requested source edit, save a separate patch against a pristine generated tree, test applying it to a fresh generation and keep both the patch and replay script. Never assume generated names or addresses survive another ROM revision.
