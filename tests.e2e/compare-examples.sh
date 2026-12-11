#!/bin/bash
# usage: tests.e2e/compare-examples.sh OUT_FOLDER [GAME...]
# Runs tests.e2e/script.examples.txt on each free example ROM of ../recompiler-genesis-examples/resources.roms (all,
# or the GAMEs named) three ways with tests.e2e/comparator: the recompiled C#, the reference interpreter in the same
# GenesisConsole (must be equal every frame) and an independent emulator (differences reported). Writes
# OUT/GAME/report.txt and side-by-side pictures; exits 1 when a game differs from the interpreter or crashes.
set -e
here=$(cd "$(dirname "$0")" && pwd)
roms=$(cd "$here/../../recompiler-genesis-examples/resources.roms" && pwd)
out=$(mkdir -p "$1" && cd "$1" && pwd)
shift
games=("$@")
if [[ ${#games[@]} -eq 0 ]]; then
  games=($(cd "$roms" && ls *.bin | sed 's/\.bin$//'))
fi
dotnet build -c Release "$here/comparator" 2>&1 | grep -E "rror\(s\)"
failed=0
for game in "${games[@]}"; do
  rm -rf "$out/$game"
  if summary=$(dotnet "$here/comparator/bin/Release/net10.0/genesis-compare.dll" "$roms/$game.bin" "$here/script.examples.txt" "$out/$game"); then
    :
  else
    failed=1
  fi
  echo "$summary" | grep -v "^report and" | sed "s/^/$game: /"
done
exit $failed
