import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import zipfile


def run(*arguments, success=True):
    result = subprocess.run(arguments, capture_output=True, text=True)
    if (result.returncode == 0) != success:
        raise RuntimeError(f"{arguments}\n{result.stdout}\n{result.stderr}")
    if success:
        return result.stdout.strip()
    return result.stderr.strip()


def release_should_contain_two_runtimes_and_one_portable_skill(release, work):
    checksums = {}
    for line in (release / "checksums.txt").read_text().splitlines():
        digest, name = line.split()
        checksums[name] = digest
    expected = {f"genesis-recompiler-{suffix}.zip" for suffix in ("linux-x64", "win-x64", "skill")}
    assert set(checksums) == expected
    for name in expected:
        assert hashlib.sha256((release / name).read_bytes()).hexdigest() == checksums[name]
        with zipfile.ZipFile(release / name) as archive:
            assert archive.testzip() is None
            if name.endswith("skill.zip"):
                assert all(path.startswith("genesis-recompiler/") for path in archive.namelist())
                assert not any(path.endswith((".bin", ".dll", ".exe", ".sram")) for path in archive.namelist())
                archive.extractall(work)
            elif name.endswith("win-x64.zip"):
                assert archive.read("genesis-recompile.exe").startswith(b"MZ")
            else:
                assert archive.read("genesis-recompile").startswith(b"\x7fELF")
                assert archive.getinfo("genesis-recompile").external_attr >> 16 & 0o111
    skill = work / "genesis-recompiler"
    assert (skill / "SKILL.md").is_file()
    return skill


def installer_should_refuse_modified_archives_before_installing(release, skill, work):
    damaged = work / "damaged"
    damaged.mkdir()
    for path in release.glob("genesis-recompiler-*.zip"):
        (damaged / path.name).write_bytes(b"modified")
    (damaged / "checksums.txt").write_bytes((release / "checksums.txt").read_bytes())
    destination = work / "bad"
    installer = skill / "scripts/install.py"
    error = run(sys.executable, installer, "--from-dir", damaged, "--destination", destination, success=False)
    assert "SHA-256 mismatch" in error
    assert not destination.exists()


def installed_cli_should_generate_build_and_run_without_a_checkout(release, skill, work):
    installer = skill / "scripts/install.py"
    target = work / "standalone CLI"
    executable = Path(run(sys.executable, installer, "--from-dir", release, "--destination", target))
    assert executable.parent == target
    assert run(executable, "--version") == (skill / "VERSION").read_text().strip()
    error = run(sys.executable, installer, "--from-dir", release, "--destination", target, success=False)
    assert "Destination already exists" in error
    rom = work / "sample.bin"
    image = bytearray(1024)
    image[:8] = bytes.fromhex("00fffe00 00000200")
    image[512:514] = bytes.fromhex("60fe")
    rom.write_bytes(image)
    assert json.loads(run(executable, "analyze", rom))["routines"] == 1
    assert json.loads(run(executable, "inspect-routine", rom, "200"))["method"] == "Routine000200"
    run(executable, "find-readers", rom, "1000000", success=False)
    game = work / "generated game"
    run(executable, rom, game, "Example")
    run("dotnet", "build", game, "-c", "Release")
    script = work / "input.txt"
    script.write_text("wait 3\n")
    shots = work / "shots"
    run("dotnet", game / "bin/Release/net10.0/Example.dll", "--script", script, shots, rom)
    assert list(shots.glob("*.png")) and (shots / "sound.wav").is_file()
    for project in ("sprite-mod", "controller-mod"):
        run("dotnet", "build", skill / "templates" / project, "-c", "Release")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Run without Python optimization")
    folder = Path(sys.argv[1]).resolve()
    with tempfile.TemporaryDirectory() as temporary:
        directory = Path(temporary).resolve()
        installed_skill = release_should_contain_two_runtimes_and_one_portable_skill(folder, directory)
        installer_should_refuse_modified_archives_before_installing(folder, installed_skill, directory)
        installed_cli_should_generate_build_and_run_without_a_checkout(folder, installed_skill, directory)
    print("Release checks passed")
