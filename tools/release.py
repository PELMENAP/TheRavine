"""Build a desktop Player from HEAD or package the report from an isolated CI checkout."""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parents[1]
TARGETS = {
    "linux": ("Linux64", "StandaloneLinux64", "TheRavine.x86_64"),
    "windows": ("Win64", "StandaloneWindows64", "TheRavine.exe"),
}


def package(project, output, platform, revision):
    _, target, binary = TARGETS[platform]
    version, editor, actual, guid = (project / "build/release-report.txt").read_text(
        encoding="utf-8-sig").splitlines()
    player = project / "build/release-player"
    if (version, editor, actual) != ("0.2.0", "6000.7.1f1", target) or not guid.strip():
        raise ValueError("Unexpected release report")
    if not (player / binary).is_file() or not (player / "TheRavine_Data/globalgamemanagers").is_file():
        raise ValueError("Incomplete Player")
    manifest = dict(version=version, unity=editor, target=target, revision=revision, buildGUID=guid)
    name = f"TheRavine-{version}-{platform}-x64"
    output.mkdir(parents=True, exist_ok=False)
    archive = output / (name + ".zip")
    with zipfile.ZipFile(archive, "x", zipfile.ZIP_DEFLATED) as bundle:
        for path in sorted(player.rglob("*")):
            relative = path.relative_to(player)
            if any(part.endswith(("_DoNotShip", "_BackUpThisFolder_ButDontShipItWithYourGame"))
                   for part in relative.parts):
                continue
            if path.is_symlink() or path.suffix.lower() in (".meta", ".pdb") or path.name.startswith(
                    ("UnityEditor.", "EntitySystem.Tests.", "Assembly-CSharp-Editor.")):
                raise ValueError(f"Unexpected Player content: {relative}")
            if path.is_file():
                bundle.write(path, relative.as_posix())
        bundle.writestr("build.json", json.dumps(manifest, indent=2) + "\n")
        bundle.write(project / "THIRD_PARTY_NOTICES.md", "THIRD_PARTY_NOTICES.md")
        for license_file in sorted((project / "docs/licenses").glob("*.txt")):
            bundle.write(license_file, "licenses/" + license_file.name)
    digest = hashlib.sha256()
    with archive.open("rb") as source:
        for block in iter(lambda: source.read(1024 * 1024), b""):
            digest.update(block)
    (output / (archive.name + ".sha256")).write_text(f"{digest.hexdigest()}  {archive.name}\n", encoding="ascii")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("platform", choices=TARGETS)
    parser.add_argument("output", type=Path)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--unity", type=Path)
    mode.add_argument("--ci-package", action="store_true")
    args = parser.parse_args()
    revision = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    if args.ci_package:
        package(ROOT, args.output, args.platform, revision)
        return
    if subprocess.check_output(["git", "status", "--porcelain"], cwd=ROOT):
        parser.error("Use a clean checkout")
    with tempfile.TemporaryDirectory(prefix="ravine-") as folder:
        project = Path(folder)
        subprocess.run(["git", "checkout-index", "--all", "--prefix=" + project.as_posix() + "/"],
                       cwd=ROOT, check=True)
        subprocess.run([str(args.unity.resolve()), "-batchmode", "-nographics", "-quit",
                        "-projectPath", str(project), "-buildTarget", TARGETS[args.platform][0],
                        "-executeMethod", "ReleaseBuild.Run", "-logFile", "-"], cwd=project, check=True)
        package(project, args.output, args.platform, revision)


if __name__ == "__main__":
    main()
