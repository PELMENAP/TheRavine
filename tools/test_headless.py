"""Exercise the real wrapper with a stand-in executable. Never launch Unity."""
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

from experiment_runner import bash_command

ROOT = Path(__file__).resolve().parents[1]
SCRIPT = ROOT / "tools/headless_run.sh"
STUB = """#!/usr/bin/env bash
set -eu
args=("$@")
while [ $# -gt 0 ]; do
  case "$1" in
    -simOut) out="$2"; shift ;;
    -simFirstReplicate) index="$2"; shift ;;
    -logFile) log="$2"; shift ;;
  esac
  shift
done
tag="$(printf 'r%03d' "$index")"
printf '%s\\n' "${args[@]}" > "$out/$tag.args"
[ -n "${SKIP_MARKER:-}" ] || echo '[HeadlessSimulation] simulation_only:' > "$log"
echo '{}' > "$out/${tag}_bench_meta.json"
echo 'time,scope' > "$out/${tag}_simulation_log_test.csv"
"""


class BackgroundRuns(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.stub = self.root / "Fake Editor"
        self.stub.write_bytes(STUB.encode())
        self.stub.chmod(0o755)
        self.out = self.root / "trial data"

    def launch(self, *args, missing=False):
        env = dict(os.environ, UNITY_PATH=str(self.stub), SKIP_MARKER="1" if missing else "")
        return subprocess.run([bash_command(), SCRIPT.as_posix(), "--out", self.out.as_posix(),
                               "--no-analyze", "--seconds", "1800", *args],
                              env=env, text=True, capture_output=True)

    def test_isolated_replicates_and_fresh_outputs(self):
        overrides = "manager.useSavedBrain=false;rules.speechEnergyCost=0.1"
        result = self.launch("--replicates", "3", "--ecology", "--set", overrides)
        self.assertEqual(result.returncode, 0, result.stderr)
        for i in range(3):
            args = (self.out / f"r{i:03d}.args").read_text().splitlines()
            self.assertIn("-batchmode", args)
            self.assertIn("-nographics", args)
            self.assertNotIn("-benchRenderOut", args)
            self.assertEqual(args[args.index("-simFirstReplicate") + 1], str(i))
            self.assertEqual(args[args.index("-simReplicates") + 1], "1")
            self.assertEqual(args[args.index("-simSet") + 1],
                             "debug.lifeLogEnabled=true;rules.lifeLeversEnabled=true;" + overrides)
        self.assertIn("already exists", self.launch().stderr)

    def test_missing_isolation_stops_batch(self):
        result = self.launch("--replicates", "2", missing=True)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("did not confirm isolation", result.stderr)
        self.assertFalse((self.out / "r001.args").exists())

    def test_rendered_is_explicit(self):
        result = self.launch("--rendered", "render.json", missing=True)
        self.assertEqual(result.returncode, 0, result.stderr)
        args = (self.out / "r000.args").read_text().splitlines()
        self.assertIn("-benchRenderOut", args)
        self.assertNotIn("-batchmode", args)
        self.assertNotIn("-nographics", args)
