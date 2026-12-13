import argparse
import hashlib
from pathlib import Path
import re
import subprocess
import tempfile
import zipfile


root = Path(__file__).resolve().parents[1]
skill = root / "skills/genesis-recompiler"


def package_skill(destination):
    with zipfile.ZipFile(destination, "x", zipfile.ZIP_DEFLATED) as archive:
        for name in ("SKILL.md", "VERSION", "agents/openai.yaml", "scripts/install.py"):
            archive.write(skill / name, f"{skill.name}/{name}")
        for path in sorted((skill / "references").glob("*.md")):
            archive.write(path, f"{skill.name}/references/{path.name}")
        for kind in ("png", "wav", "z80"):
            path = root / f"resources.howto/howto.change-{kind}-resource.txt"
            archive.write(path, f"{skill.name}/references/{path.name}")
        for template, implementation in (("sprite-mod", "mods/SpriteTint/SpriteColorV1.cs"),
                                         ("controller-mod", "tests.e2e/mods/Follow/PlayerTwoV1.cs")):
            path = root / implementation
            directory = f"{skill.name}/templates/{template}"
            archive.write(path, f"{directory}/{path.name}")
            archive.write(skill / "templates/Mod.csproj", f"{directory}/{path.parent.name}.csproj")


def package_cli(destination, runtime, version):
    with tempfile.TemporaryDirectory() as temporary:
        subprocess.run(["dotnet", "publish", root / "src/GenesisRecompiler.Cli", "-c", "Release",
                        "-r", runtime, "--self-contained", "true", "-p:DebugType=None",
                        f"-p:Version={version}", "-o", temporary], check=True)
        directory = Path(temporary)
        with zipfile.ZipFile(destination, "x", zipfile.ZIP_DEFLATED) as archive:
            for path in sorted(directory.rglob("*")):
                if path.is_file():
                    archive.write(path, path.relative_to(directory))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("destination", type=Path)
    parser.add_argument("--tag", help="Require the release tag to match the skill version")
    options = parser.parse_args()
    version = (skill / "VERSION").read_text().strip()
    if not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", version) or options.tag and options.tag != "v" + version:
        raise SystemExit("Release tag must match skills/genesis-recompiler/VERSION")
    destination = options.destination.resolve()
    destination.mkdir(parents=True)
    package_skill(destination / "genesis-recompiler-skill.zip")
    for runtime in ("linux-x64", "win-x64"):
        package_cli(destination / f"genesis-recompiler-{runtime}.zip", runtime, version)
    with (destination / "checksums.txt").open("x", encoding="ascii", newline="\n") as output:
        for archive in sorted(destination.glob("*.zip")):
            print(hashlib.sha256(archive.read_bytes()).hexdigest(), archive.name, sep="  ", file=output)


if __name__ == "__main__":
    main()
