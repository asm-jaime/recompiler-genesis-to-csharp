# Genesis recompiler: Sega Genesis / Mega Drive ROM to C#

Turns the 68000 code of a Genesis ROM into C# that runs the same instructions on GenesisRecompiler.Runtime.
No emulator runs the game: the reference interpreter exists only to prove the recompiled code equal.

Start with starting.point.txt; the task in front of us is current.task.txt; how-tos are resources.howto/howto.*.txt
(.txt only in resources.howto/).
starting.point.txt is context for every task (goal, how it works, layout, commands), not a tracker: no dates,
results or progress.

## Layout

src/GenesisRecompiler/            decoder, routine discovery, C# writer (ROM in, C# out)
src/GenesisRecompiler.Runtime/    RecompiledMachine: what recompiled code calls; later the Genesis hardware
reference/GenesisRecompiler.Reference/   68000 interpreter, proven by the SingleStepTests vectors; tests only
tests/GenesisRecompiler.Tests/    unit tests; must stay fast (whole suite in seconds)
fixtures/m68000/samples.json.bin  20 vectors from each of the 127 SingleStepTests families (provenance.txt)

## Rules

- src/ never references reference/. Only tests compare recompiled code with the reference interpreter.
- No ROM, savestate or other copyrighted game data in the repository. Tests use vectors, hand-assembled
  programs and free homebrew ROMs.
- Tests are executable facts: named test first, see it fail, smallest fix, then run all tests.
- Never weaken, delete, rename or skip a passing test without the user's approval.
- Test names in snake_case: feature_should_expected_behavior. Use [Test] only. // Arrange // Act // Assert.

## Code style

- No comments, except // Arrange, // Act, // Assert in tests.
- Self-explanatory names; no short or single-letter variables.
- No ternary operators. Always braces.
- Prefer pattern matching and switch expressions; `value is false` over `!value` where readable.
- No static classes, methods or properties: use instances. Static stays only for constants, where C# or the
  test framework requires it, and for members that create their own type.
- Match the style of the file you edit.

## Commits

End commit messages with: Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
