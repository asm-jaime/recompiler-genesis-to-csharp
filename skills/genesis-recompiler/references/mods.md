# Build an independent mod

Use the game's own GameMods.cs to check available contracts in older projects. The release skill contains two standalone examples. Copy one template to a fresh folder outside the game, edit it there and run `dotnet build -c Release` in that folder. In a recompiler checkout the template sources are mods/SpriteTint and tests.e2e/mods/Follow. The release adds standalone project files.

Place the resulting DLL and matching JSON with the same stem under `mods/` **beside the game executable**, normally bin/Release/net10.0 or the published folder. JSON profile keys are lowercase SHA-1 of the ROM. Get it from Program.cs or the analyze report. Example profiles below contain illustrative values, to be replaced with verified facts.

## templates/sprite-mod

SpriteTint.dll and SpriteTint.json

```json
{
  "contract": "genesis.sprite-color/1",
  "profiles": {"ROM_SHA1": "10 20 1 112233=ABCDEF AABBCC=EE5522"}
}
```

Public SpriteColorV1(string profile) provides int Recolor(int tile, int paletteIndex, int rgb). The example matches inclusive decimal tile range, palette line 0..3 and original hex RGB. Only visible sprite pixels reach this hook. It leaves plane pixels and game memory intact. Check for tile reuse and skipped colors during fades.

To identify slots, work on a disposable generated copy. In GameHost.RunScript, observe console.Video.Sprites.Entry(link) at a known shot. Start with link 0, follow entry.Link until 0 or 80 entries. Compare ScreenX, ScreenY, WidthCells, HeightCells, Attribute.Tile and Attribute.PaletteLine with the shot. Coordinates use 8-pixel cells and the host centers narrow screens. Inspect console.Video.Palettes.Rgb(line, index, ColorIntensity.Normal) and compare several poses. Discard instrumentation before testing the standalone mod.

## templates/controller-mod

Follow.dll and Follow.json

```json
{
  "contract": "genesis.player-two/1",
  "profiles": {"ROM_SHA1": "0002 0004 2"}
}
```

Public PlayerTwoV1(string profile) provides string Choose(ReadOnlySpan<byte> ram). Follow compares two aligned big-endian words in 64 KiB work RAM. Profile fields are hexadecimal target and player row offsets, then a decimal centre offset. Only use this policy for games with suitable coordinates. The host accepts Up, Down, Left, Right, A, B, C, Start or None each frame. Player one remains independent. Verify both directions and a gameplay outcome separately.

## Trust and removal

A mod runs with the player's permissions. Review its source or verify a trusted independent digest. After approval append the DLL SHA-256 alone on a new line in trusted-mods.txt beside the game executable, outside mods/. Preserve other approvals. Review JSON separately. Only activate one package per contract. A conflict disables competing packages. Check the loaded-mod message on restart. An updated DLL needs a new approved digest.

Use --no-mods for comparison. To remove the mod move its pair outside mods/ and remove only its own approval if unused. Preserve the separate project and profile for regeneration.
