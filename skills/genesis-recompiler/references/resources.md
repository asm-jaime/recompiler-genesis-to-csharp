# Editable graphics and sound

Use an isolated copy of rom.bin beside the generated project and a script that reaches the wanted content.

```sh
dotnet bin/Release/net10.0/MyGame.dll --extract input.txt resources rom.bin
dotnet bin/Release/net10.0/MyGame.dll --script input.txt edited rom.bin
```

The game loads resources beside the ROM. Extraction keeps existing edits. F12 captures observed content in windowed play. Preserve originals separately. For detailed file formats open the following guides next to this file in the release, or under resources.howto in a source checkout.

- howto.change-png-resource.txt covers resources.txt, graphics and layouts. Keep indexed 4-bit or 8-bit PNG, indices 0..15, transparent index 0 and original tile positions. The game chooses the palette. Use a sprite-color DLL for a new RGB color.
- howto.change-wav-resource.txt covers sounds.txt and mono signed PCM16 WAVs. Modify one channel clip and compare stereo sound.wav. A clip can be shared by several events.
- howto.change-z80-resource.txt covers z80/programs.txt and program-NNN.asm.txt. Preserve byte lengths, addresses and the matching index. This changes executed driver code. Test it with an isolated save.

Inspect the loader diagnostics for refused assets and actual replacements. Use --original to disable both resources and mods, or --no-mods to leave resource edits enabled. Moving a changed file aside and restarting should restore its original effect. Check it with the same script.
