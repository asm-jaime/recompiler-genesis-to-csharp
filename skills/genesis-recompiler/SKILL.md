---
name: genesis-recompiler
description: Turn a supplied Sega Genesis or Mega Drive ROM into a standalone C# game with genesis-recompile, investigate its code and RAM, create reversible gameplay, sprite or sound edits, and verify or publish the resulting game. Use in a game folder even without a recompiler checkout.
---

# Genesis Recompiler

Use the user's ROM or existing generated project. Keep ROMs, saves and extracted game data private. Work in a fresh directory outside source repositories. Preserve existing edits before regeneration. Resolve the paths below relative to this skill's directory. Run game commands from the generated project root.

## Locate the tools

For an existing game, start with its project, `Program.cs` and `Recompiled/`. Running, extracting resources and installing mods work without the recompiler. For generation and analysis, look for `genesis-recompile` on PATH or run `python3 scripts/install.py` to print the expected per-user path. Compare the executable's `--version` with `VERSION`. Use the full executable path in place of `genesis-recompile` below.

If the matching CLI is missing, explain the download and destination and get approval before installing. Choose one command, using Python 3.9+ (`py -3` on Windows).

- Online, run `python3 scripts/install.py --install` to download the matching Windows x64 or Linux x64 archive and checksums.txt.
- Offline, run `python3 scripts/install.py --from-dir DIRECTORY` with both files in DIRECTORY. This replaces `--install`.

Both modes check SHA-256 before extraction and print the executable path. Use a fresh `--destination DIRECTORY` to choose another location. The CLI is self-contained. Building games and mods needs the .NET 10 SDK. Only windowed play needs SDL2.

## Generate and run

Use a fresh output path and a simple alphanumeric project name starting with a letter. Keep the original ROM unchanged. Copy it as rom.bin into the new project for isolated windowed saves, or pass its absolute path to --script. Keep additional projects, mods and backups outside the game's source tree.

```sh
genesis-recompile "/path/to/game.bin" "/path/to/new-game" MyGame
cd "/path/to/new-game"
dotnet build MyGame.csproj -c Release
dotnet bin/Release/net10.0/MyGame.dll --original --script input.txt before "/path/to/game.bin"
```

Create input.txt first using [verification](references/verification.md). Check the exit code and inspect the frames. Report generation counts, paths and which gameplay was actually reached. A build alone proves compilation.

## Choose the smallest change

- [Investigation](references/investigate.md) links fields, instruction sites and generated methods. Distinguish observed facts from hypotheses about game state.
- [Mods](references/mods.md) covers player two and sprite colors. A controller needs an existing two-player mode. For other decisions trace the original code and keep a game-local patch.
- [Resources](references/resources.md) covers indexed artwork, channel audio and Z80 assembly. Extract from a script that reaches the asset.
- [Verification and delivery](references/verification.md) covers baseline, changed and restored runs and publishing. Only deploy to a destination the user authorized.

Finish with the artifact locations, exact launch and undo steps, observed changes and remaining limits. Never claim complete gameplay coverage from a short replay.
