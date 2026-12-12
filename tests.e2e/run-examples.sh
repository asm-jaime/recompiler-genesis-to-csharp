#!/bin/bash
# usage: tests.e2e/run-examples.sh OUT_FOLDER [--record] [--resources] [GAME...]
# Recompiles the free homebrew ROMs of ../recompiler-genesis-examples/resources.roms (all of them, or the GAMEs
# named), builds each project, runs tests.e2e/script.examples.txt windowless with --original and compares the PNG
# SHA-1s with tests.e2e/baseline/GAME.sha1. --record writes that baseline instead (only for a game that plays the
# whole script). --resources runs the script a second time with resources loaded: the ROM is copied to
# OUT_FOLDER/rom-GAME/, its graphics and sounds are extracted into OUT_FOLDER/rom-GAME/resources/ once (kept, so they can be
# edited and the run repeated) and the shots of that run are compared with the same baseline.
set -e
here=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$here/.." && pwd)
roms=$(cd "$repo/../recompiler-genesis-examples/resources.roms" && pwd)
out=$(mkdir -p "$1" && cd "$1" && pwd)
shift
record=false
resources=false
while [[ ${1:-} == --* ]]; do
  case $1 in
    --record) record=true ;;
    --resources) resources=true ;;
    *) echo "unknown option $1"; exit 2 ;;
  esac
  shift
done
games=("$@")
if [[ ${#games[@]} -eq 0 ]]; then
  games=($(cd "$roms" && ls *.bin | sed 's/\.bin$//'))
fi
dotnet build -c Release "$repo/src/GenesisRecompiler.Cli" 2>&1 | grep -E "rror\(s\)"
for game in "${games[@]}"; do
  rm -rf "$out/$game"
  dotnet "$repo/src/GenesisRecompiler.Cli/bin/Release/net10.0/genesis-recompile.dll" "$roms/$game.bin" "$out/$game" | head -1
  (cd "$out/$game" && dotnet build -c Release 2>&1 | grep -E " error " | head -3) || true
done
for game in "${games[@]}"; do
  dll=$out/$game/bin/Release/net10.0/$(basename "$(ls "$out/$game"/*.csproj)" .csproj).dll
  shots=$out/shots-$game
  rm -rf "$shots"
  result=$( (cd "$out/$game" && dotnet "$dll" --script "$here/script.examples.txt" "$shots" "$roms/$game.bin" --original 2>&1) | grep -E "^script ran|stopped at|Exception" | head -2 | tr '\n' ' ')
  baseline=$here/baseline/$game.sha1
  if [[ $result == *"stopped at"* ]]; then
    echo "$game: CRASH $result"
  elif $record; then
    (cd "$shots" && sha1sum *.png) > "$baseline"
    echo "$game: baseline recorded ($result)"
  elif [[ ! -f $baseline ]]; then
    echo "$game: plays, no baseline yet ($result)"
  elif (cd "$shots" && sha1sum *.png) | diff -q - "$baseline" > /dev/null; then
    echo "$game: shots equal"
  else
    echo "$game: SHOTS DIFFER"
  fi
  if $resources; then
    copy=$out/rom-$game
    mkdir -p "$copy"
    cp "$roms/$game.bin" "$copy/$game.bin"
    if [[ ! -f $copy/resources/resources.txt || ! -f $copy/resources/sounds.txt ]]; then
      (cd "$out/$game" && dotnet "$dll" --extract "$here/script.examples.txt" "$copy/resources" "$copy/$game.bin" 2>&1) | grep -E "^resources in|^sounds in" | sed "s/^/$game: extracted /"
    fi
    shots=$out/shots-resources-$game
    rm -rf "$shots"
    log=$( (cd "$out/$game" && dotnet "$dll" --script "$here/script.examples.txt" "$shots" "$copy/$game.bin" 2>&1) )
    echo "$log" | grep -E "refused|^resources in|^pixels drawn|^sounds played|^68000 sound writes|stopped at" | sed "s/^/$game: /"
    if cmp -s "$out/shots-$game/sound.wav" "$shots/sound.wav"; then
      echo "$game: sound with resources equal"
    else
      echo "$game: SOUND WITH RESOURCES DIFFERS"
    fi
    if [[ -f $baseline ]] && (cd "$shots" && sha1sum *.png) | diff -q - "$baseline" > /dev/null; then
      echo "$game: shots with resources equal"
    else
      echo "$game: SHOTS WITH RESOURCES DIFFER"
    fi
  fi
done
