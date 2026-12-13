from dataclasses import dataclass
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import sys


here = Path(__file__).resolve().parent
repo = here.parents[1]
roms = repo.parent / "recompiler-genesis-examples/resources.roms"
pong = "cd517890b17d44cc39e22c3d88cff63df80d8bcc"
tanks = "04a48580d2008410087e875865d6bc0e8fcf2c1d"


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


@dataclass(frozen=True)
class Frame:
    number: int
    first: int
    second: int
    state: str
    ball_row: int
    ball_column: int
    left: int
    right: int
    left_score: int
    first_tank: int
    second_tank: int


def frames(folder):
    result = {}
    for line in (folder / "frames.txt").read_text().splitlines():
        number, first, second, state, *observations = line.split()
        frame = Frame(int(number), int(first), int(second), state, *map(int, observations))
        assert frame.number == len(result) + 1
        result[frame.number] = frame
    return result


def second_pad_should_move_only_the_right_paddle(before, held):
    original = frames(before)
    moved = frames(held)
    assert original[159].right == 11
    assert moved[159].right == 3
    assert original[159].left == moved[159].left == 7
    assert digest(before / "001-held-f159.png") != digest(held / "001-held-f159.png")


def follower_should_return_the_ball(before, updated):
    original = frames(before)
    followed = frames(updated)
    assert (followed[96].ball_row, followed[96].right, followed[97].second) == (12, 11, 1)
    assert (followed[152].ball_row, followed[152].right, followed[153].second) == (4, 1, 2)
    assert original[320].left_score == 1
    assert followed[320].left_score == 0
    assert [followed[number].ball_column for number in (296, 304, 320)] == [35, 37, 33]


def same_dll_should_follow_the_first_tank(before, held, updated):
    followed = frames(updated)
    assert frames(before)[161].second_tank == 12
    assert frames(held)[161].second_tank == 11
    assert followed[161].first_tank == followed[161].second_tank == 10
    assert followed[209].first_tank == followed[209].second_tank == 13
    assert digest(before / "001-held-f161.png") != digest(updated / "001-held-f161.png")


def opponent_should_move_towards_the_ball(original):
    trace = frames(original)
    assert (trace[96].ball_row, trace[96].right, trace[100].right) == (12, 11, 10)
    assert (trace[152].ball_row, trace[152].right, trace[156].right) == (4, 1, 2)
    log = (original.parent / "computer.log").read_text()
    assert "8770 target=10 paddle=11\n8782 write=10" in log
    assert "8770 target=2 paddle=1\n8776 write=2" in log


def changed_target_should_reverse_one_move(original, changed):
    baseline = frames(original)
    trace = frames(changed)
    assert all(baseline[number] == trace[number] for number in range(1, 100))
    assert all((frame.first, frame.second) == (trace[number].first, trace[number].second)
               for number, frame in baseline.items())
    assert trace[100].right == 12
    assert trace[104].right == 11
    assert digest(original / "000-choice-f103.png") != digest(changed / "000-choice-f103.png")
    log = (changed.parent / "changed.log").read_text()
    assert log.count("changed target at 8770") == 1
    assert "8770 target=12 paddle=11\n8776 write=12" in log


def run(*command, **options):
    subprocess.run(command, check=True, **options)


def build(project):
    run("dotnet", "build", "-c", "Release", "--nologo", "-v:q", project)


def replace_once(path, original, replacement):
    source = path.read_text()
    if source.count(original) != 1:
        raise ValueError(f"Expected one {original} in {path}")
    path.write_text(source.replace(original, replacement))


def add_prototype(project):
    shutil.copy(here / "PlayerTwo.cs", project)
    shutil.copy(here / "Replay/FrameTrace.cs", project)
    shutil.copy(here.parent / "comparator/ConsoleState.cs", project)
    host = project / "Host/GameHost.cs"
    replace_once(host, "var clock = Stopwatch.StartNew();", """var player = PlayerTwo.Start(romSha1, original);
        var clock = Stopwatch.StartNew();""")
    replace_once(host, "console.SetButtons(controls.AdvanceTick().Held, GenesisButtons.None);",
                 "player.SetButtons(console, controls.AdvanceTick().Held);")
    replace_once(host, "var shots = 0;", """var shots = 0;
        var player = PlayerTwo.Start(romSha1, original || resourcesFolder is not null);
        var trace = new FrameTrace(console);
        Directory.CreateDirectory(outputFolder);
        using var frames = File.CreateText(Path.Combine(outputFolder, "frames.txt"));""")
    replace_once(host, "var step = script.Advance(console.Frames);", """frames.WriteLine(trace.Capture());
            var step = script.Advance(console.Frames);""")
    replace_once(host, "console.SetButtons(step.Held, GenesisButtons.None);",
                 "player.SetButtons(console, step.Held);")


def add_opponent_probe(project):
    site = "machine.Instruction(0x8770, program);"
    source, = [path for path in (project / "Recompiled").rglob("*.cs") if site in path.read_text()]
    replace_once(source, site, site + """
        if (machine.Devices is GenesisRecompiler.Runtime.Hardware.GenesisConsole { Frames: 99 }
            && machine.AddressRegisters[0] == 10 && (ushort)machine.DataRegisters[1] == 11
            && Environment.GetEnvironmentVariable("PONG_CHANGE_CHOICE") == "1")
        {
            machine.AddressRegisters[0] = 12;
            Console.WriteLine("changed target at 8770");
        }
        Console.WriteLine($"8770 target={machine.AddressRegisters[0]} paddle={(ushort)machine.DataRegisters[1]}");""")
    for address in ("8776", "8782"):
        write = f"machine.Instruction(0x{address}, program);"
        replace_once(source, write, write + f'\n        Console.WriteLine($"{address} write={{(ushort)machine.DataRegisters[1]}}");')


def generate(output, game, name, identity, probe=False):
    project = output / name
    rom = roms / f"{game}.bin"
    if hashlib.sha1(rom.read_bytes()).hexdigest() != identity:
        raise ValueError(f"Unknown revision of {game}")
    run("dotnet", repo / "src/GenesisRecompiler.Cli/bin/Release/net10.0/genesis-recompile.dll", rom, project, name)
    add_prototype(project)
    if probe:
        add_opponent_probe(project)
    build(project)
    shutil.copy(rom, project / "rom.bin")
    return project / f"bin/Release/net10.0/{name}.dll"


def play(game, script, label, approved="", *options, change="0"):
    project = game.parents[3]
    folder = project / label
    environment = dict(os.environ, GENESIS_PAD2_SHA256=approved, PONG_CHANGE_CHOICE=change)
    with (project / f"{label}.log").open("w") as log:
        run("dotnet", game, *options, "--script", here / f"{script}.txt", folder,
            cwd=project, env=environment, stdout=log)
    return folder


def compare(folder):
    run("dotnet", here / "Replay/bin/Release/net10.0/Replay.dll",
        folder.parent / "rom.bin", folder / "frames.txt", cwd=folder)


def equal_runs(first, second):
    assert {file.name: digest(file) for file in first.iterdir()} == {file.name: digest(file) for file in second.iterdir()}


def controls(game, script, identity, hold, follow):
    mods = game.parent / "mods"
    mods.mkdir()
    binary = digest(game)
    before = play(game, script, "before")
    shutil.copy(here / "pad2.json", mods)
    library = mods / "pad2.dll"
    shutil.copy(hold, library)
    held = play(game, script, "held", digest(hold))
    shutil.copy(follow, library)
    equal_runs(before, play(game, script, "unapproved", digest(hold)))
    equal_runs(before, play(game, script, "disabled", digest(follow), "--original"))
    updated = play(game, script, "updated", digest(follow))
    library.unlink()
    equal_runs(before, play(game, script, "removed", digest(follow)))
    assert digest(game) == binary
    first_pad = [frame.first for frame in frames(before).values()]
    for folder in (held, updated):
        assert [frame.first for frame in frames(folder).values()] == first_pad
    assert [frame.number for frame in frames(held).values() if frame.second == 1] == list(range(142, 160))
    print(game.name, binary, "unchanged after restarts, original replay restored", flush=True)
    if identity == pong:
        second_pad_should_move_only_the_right_paddle(before, held)
        follower_should_return_the_ball(before, updated)
    else:
        same_dll_should_follow_the_first_tank(before, held, updated)
    for folder in (before, held, updated):
        compare(folder)
    return updated


def main(output):
    if not __debug__:
        raise RuntimeError("Run without Python optimization so all checks execute")
    if output.is_relative_to(repo):
        raise ValueError("Choose a new directory outside the repository")
    output.mkdir(parents=True)
    for project in (repo / "src/GenesisRecompiler.Cli", here / "Hold", here / "Follow", here / "Replay"):
        build(project)
    hold = here / "Hold/bin/Release/net10.0/Hold.dll"
    follow = here / "Follow/bin/Release/net10.0/Follow.dll"
    print("Follow SHA256", digest(follow), flush=True)
    rally = generate(output, "pong", "Rally", pong)
    updated = controls(rally, "pong", pong, hold, follow)
    arena = generate(output, "tank-battle", "Arena", tanks)
    controls(arena, "tank-battle", tanks, hold, follow)
    rematch = generate(output, "pong", "Rematch", pong, probe=True)
    shutil.copytree(rally.parent / "mods", rematch.parent / "mods")
    shutil.copy(follow, rematch.parent / "mods/pad2.dll")
    equal_runs(updated, play(rematch, "pong", "regenerated", digest(follow)))
    original = play(rematch, "opponent", "computer")
    opponent_should_move_towards_the_ball(original)
    compare(original)
    changed = play(rematch, "opponent", "changed", change="1")
    changed_target_should_reverse_one_move(original, changed)
    print("Controller and opponent checks passed", output)


if __name__ == "__main__":
    main(Path(sys.argv[1]).resolve())
