import hashlib
import json
from pathlib import Path
import tempfile
import unittest
import zipfile

from release import package, TARGETS


class PackageTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.player = self.root / "build/release-player"
        self.report = self.root / "build/release-report.txt"
        self.out = self.root / "out"
        (self.player / "TheRavine_Data").mkdir(parents=True)
        (self.player / "TheRavine_Data/globalgamemanagers").write_bytes(b"fixture")
        (self.root / "THIRD_PARTY_NOTICES.md").write_text("fixture")

    def test_desktop_archives_and_checksums(self):
        for platform, (_, target, binary) in TARGETS.items():
            output = self.out / platform
            self.report.write_text(f"0.2.0\n6000.7.1f1\n{target}\nguid\n")
            exe = self.player / binary
            exe.write_bytes(b"fixture")
            exe.chmod(0o755)
            debug = self.player / "TheRavine_BurstDebugInformation_DoNotShip"
            debug.mkdir(exist_ok=True)
            (debug / "data").touch()
            package(self.root, output, platform, "revision")
            archive = output / f"TheRavine-0.2.0-{platform}-x64.zip"
            digest = hashlib.sha256(archive.read_bytes()).hexdigest()
            self.assertEqual(archive.with_suffix(".zip.sha256").read_text(), f"{digest}  {archive.name}\n")
            with zipfile.ZipFile(archive) as bundle:
                self.assertIsNone(bundle.testzip())
                self.assertIn(binary, bundle.namelist())
                self.assertFalse(any("DoNotShip" in name for name in bundle.namelist()))
                self.assertEqual(json.loads(bundle.read("build.json"))["revision"], "revision")
            with self.assertRaises(FileExistsError):
                package(self.root, output, platform, "revision")
            self.assertEqual(hashlib.sha256(archive.read_bytes()).hexdigest(), digest)
            exe.unlink()

    def test_rejects_mismatched_target_version_and_missing_binary(self):
        for version, target in [("0.1.0", "StandaloneLinux64"), ("0.2.0", "StandaloneWindows64"),
                                ("0.2.0", "StandaloneLinux64")]:
            self.report.write_text(f"{version}\n6000.7.1f1\n{target}\nguid\n")
            with self.assertRaises(ValueError):
                package(self.root, self.out, "linux", "revision")
            self.assertFalse(self.out.exists())
