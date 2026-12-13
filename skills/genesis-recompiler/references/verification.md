# Replay and delivery

Seed input.txt with a short observation run. Adjust timing and buttons based on the pictures and the selected mode. Put one command per line.

```text
wait 180
shot title
press start 8 120
shot start
press right+a 30 10
shot moved
```

Press arguments are buttons, held frames and released frames. --script runs windowless from power-on and saves numbered PNGs plus stereo sound.wav. Use a fresh output folder per run. A script that only reaches a title cannot verify gameplay.

1. Capture the unchanged game first. For existing player edits preserve them and also capture --original when needed.
2. Repeat with one controlled change. Check process status, crash.txt if new, loader messages and the intended pixels, sound or behaviour. Check unrelated output too. For a DLL mod hash the game binary before and after.
3. Disable or remove only that change. For compiled source edits reverse the patch and rebuild. `--original` bypasses resource edits and DLL mods only. Compare restored screenshots and sound with the appropriate baseline by hash. For regeneration reinstall the saved package or reapply the saved patch in a fresh tree and repeat. Report any divergence. Reference-interpreter comparisons need the developer checkout.

Run the game in a window with `dotnet bin/Release/net10.0/MyGame.dll rom.bin`. Saves live beside the ROM. Use an isolated copy to protect existing saves.

For a local Windows or Linux release use the generated command.release.sh under Bash, first with show and then with `release --host local --folder OUTPUT --runtime win-x64` or linux-x64. Check the destination and review command.release.settings before running, since it is sourced as shell code. On Windows without Bash, dotnet publish -c Release -r win-x64 --self-contained true -o OUTPUT builds the executable. Supply matching SDL2.dll, the player's ROM and intended resources separately.

The generated release script can include rom.bin and editable resources, uses a cached stage, and sends changed files only. Inspect the stage for stale or private material before delivery. Keep mod DLLs, profiles and user approvals separate from the base game. Confirm the player can launch with and without the mod.
