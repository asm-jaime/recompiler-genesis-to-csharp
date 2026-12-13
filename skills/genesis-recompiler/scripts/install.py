import argparse
import hashlib
from pathlib import Path
import platform
import re
import shutil
import tempfile
from urllib.request import urlopen
import zipfile


def fetch(name, destination, source, url):
    if source is not None:
        shutil.copyfile(source / name, destination)
        return
    with urlopen(f"{url}/{name}", timeout=90) as response, destination.open("wb") as output:
        shutil.copyfileobj(response, output)


def install(target, source, version, runtime):
    if target.exists():
        raise SystemExit(f"Destination already exists: {target}")
    url = f"https://github.com/asm-jaime/recompiler-genesis-to-csharp/releases/download/v{version}"
    name = f"genesis-recompiler-{runtime}.zip"
    target.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=target.parent) as temporary:
        work = Path(temporary)
        checksums = work / "checksums.txt"
        archive = work / name
        fetch(checksums.name, checksums, source, url)
        digests = [parts[0] for line in checksums.read_text(encoding="utf-8").splitlines()
                   if len(parts := line.split()) == 2 and parts[1] == name]
        fetch(name, archive, source, url)
        if digests != [hashlib.sha256(archive.read_bytes()).hexdigest()]:
            raise SystemExit(f"SHA-256 mismatch or missing checksum for {name}")
        staged = work / "runtime"
        staged.mkdir()
        with zipfile.ZipFile(archive) as package:
            for member in package.infolist():
                if not (staged / member.filename).resolve().is_relative_to(staged) or ":" in member.filename:
                    raise SystemExit("Invalid path in release archive")
            package.extractall(staged)
        executable = staged / executable_name(runtime)
        if not executable.is_file():
            raise SystemExit("CLI executable missing from release")
        executable.chmod(0o755)
        staged.rename(target)


def executable_name(runtime):
    if runtime == "win-x64":
        return "genesis-recompile.exe"
    return "genesis-recompile"


def main():
    parser = argparse.ArgumentParser(description="Locate the matching CLI, or install it after approval.")
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--install", action="store_true", help="Download from the matching GitHub release")
    mode.add_argument("--from-dir", type=Path, help="Use local ZIP and checksums.txt instead of the network")
    parser.add_argument("--destination", type=Path, help="Fresh installation directory")
    options = parser.parse_args()
    version = (Path(__file__).resolve().parents[1] / "VERSION").read_text().strip()
    if not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", version):
        raise SystemExit("Invalid skill version")
    runtime = {"Windows": "win-x64", "Linux": "linux-x64"}.get(platform.system())
    if not runtime or platform.machine().lower() not in {"amd64", "x86_64"}:
        raise SystemExit("This release provides Windows x64 and Linux x64 only")
    target = options.destination or Path.home() / ".local" / "share" / "genesis-recompiler" / version / runtime
    target = target.expanduser().resolve()
    if options.install or options.from_dir is not None:
        install(target, options.from_dir, version, runtime)
    print(target / executable_name(runtime))


if __name__ == "__main__":
    main()
