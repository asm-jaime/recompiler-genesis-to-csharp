# Genesis Recompiler

Turn a Sega Genesis / Mega Drive ROM into a standalone C# project you can read, run and change.
The recompiler translates 68000 routines to C# and includes the runtime and host sources in each project.
Keep your own ROM available. The generated game checks its SHA-1 and reads game data from it at launch.

## Downloads

Choose a [GitHub release](https://github.com/asm-jaime/recompiler-genesis-to-csharp/releases/latest).
The CLI runs without a source checkout or .NET installation. To build generated games or mods, install the .NET 10 SDK.
Windowed play also needs SDL2. Scripted tests run without a display.

| Download | Use |
| --- | --- |
| [Windows x64](https://github.com/asm-jaime/recompiler-genesis-to-csharp/releases/latest/download/genesis-recompiler-win-x64.zip) | Standalone `genesis-recompile.exe` |
| [Linux x64](https://github.com/asm-jaime/recompiler-genesis-to-csharp/releases/latest/download/genesis-recompiler-linux-x64.zip) | Standalone `genesis-recompile` |
| [Codex skill](https://github.com/asm-jaime/recompiler-genesis-to-csharp/releases/latest/download/genesis-recompiler-skill.zip) | Instructions, optional CLI installer, resource guides and two mod templates |
| [SHA-256 checksums](https://github.com/asm-jaime/recompiler-genesis-to-csharp/releases/latest/download/checksums.txt) | Verify downloaded ZIPs before extracting |

Download `checksums.txt` from the same release. In the download folder run `sha256sum --check --ignore-missing checksums.txt` on Linux.
On Windows compare the output of `Get-FileHash .\genesis-recompiler-*.zip -Algorithm SHA256` with the matching lines in `checksums.txt`.

## Use with Codex

Start with the skill ZIP. Extract its single `genesis-recompiler` folder into the `skills` directory under your Codex home.
With the default location, the result is `~/.codex/skills/genesis-recompiler/SKILL.md` on Linux or
`$HOME\.codex\skills\genesis-recompiler\SKILL.md` in PowerShell. Start a fresh session in your game folder and try

> $genesis-recompiler Build my rom.bin into a new project, capture a scripted run and show me which routines update the player position.

The skill looks for the matching CLI and asks before downloading it. Its optional installer uses Python 3.9+,
checks the SHA-256 digest before extracting and prints the executable path. It leaves PATH unchanged.
To install offline, put the CLI ZIP and `checksums.txt` together, then run the following from the skill folder
(use `py -3` on Windows).

    python3 scripts/install.py --from-dir /path/to/downloads

Existing generated games can run, extract resources and load compatible mods without the CLI.
Keep ROMs, saves and extracted assets private.

## Use the CLI directly

Extract your platform ZIP into a fresh directory. Keep all files together. Use the full executable path
in place of `genesis-recompile` below, or add its directory to PATH. If the Linux extractor dropped
permissions, run `chmod +x genesis-recompile` inside the extracted folder.

    genesis-recompile --version
    genesis-recompile GAME.bin OUT MyGame
    dotnet run -c Release --project OUT -- GAME.bin

Use a new output directory for each generation to preserve edits.
Read-only commands return JSON. Pick an exact hexadecimal field start from `analyze` (record zero for tables),
then use a returned routine entry. These example addresses depend on the ROM.

    genesis-recompile analyze GAME.bin
    genesis-recompile find-readers GAME.bin FF1002
    genesis-recompile find-writers GAME.bin FF1002
    genesis-recompile inspect-routine GAME.bin 000240

Look in `OUT/Recompiled/Data/` for typed views over RAM fields and table records. The recompiler groups
related routines in `OUT/Recompiled/Behaviour/`. Unassigned routines stay in `RecompiledProgram.cs`.

`Recompiler.Core` runs independent analysis passes on the same decoded program. `GenesisPipeline` selects
the passes for fixed RAM, indexed tables and counted pointer loops. The [readable output guide](resources.howto/howto.readable-output.txt)
shows how to compare each pass with the baseline and explains the limits of automatic grouping.

Press F12 to save the graphics and channel sounds used so far to `resources/` next to the ROM.
Edit the [indexed PNGs](resources.howto/howto.change-png-resource.txt) or
[mono PCM16 WAVs](resources.howto/howto.change-wav-resource.txt), then restart to use the edits.
Pass `--original` before the ROM path to bypass resource edits and DLL mods. A windowless `--script` run writes screenshots
and a stereo `sound.wav` mix.

See the [gameplay mod guide](resources.howto/howto.gameplay-mods.txt) for player two and sprite color contracts.
Use `--no-mods` to disable DLL mods while keeping edited resources. Undo source edits by restoring the code and rebuilding.

## Build and test from source

    dotnet test --project tests/GenesisRecompiler.Tests
    dotnet run --project src/GenesisRecompiler.Cli -- GAME.bin OUT MyGame

The suite includes 2,540 sampled SingleStepTests vectors across 127 instruction families.
It compiles generated C# in memory and checks register, status, program counter and memory results
or an explicit rejection for unsupported instructions. Game compatibility also depends on discovery and hardware behaviour.

To package a release on Linux, use a fresh destination. Run the verification script against those same files on both platforms.

    python3 release/package.py artifacts/release
    python3 tests.e2e/verify-release.py artifacts/release

The release workflow checks the tag against `v` plus [VERSION](skills/genesis-recompiler/VERSION),
runs the suite and tests the archives on Linux and Windows before publishing them together.
