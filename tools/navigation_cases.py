#!/usr/bin/env python3
"""Print paired headless navigation trials. Pass --run to execute with UNITY_PATH."""
import argparse
from pathlib import Path
import shlex
import subprocess

from experiment_runner import bash_command

POPULATIONS = (100, 1000, 10000, 50000)
ZONE = "scenario.colonies.Array.data[0]."
CASES = {
    "explore": {"manager.spawnRadius": 180, ZONE+"foodMultiplier": 0.5},
    "familiar": {"manager.spawnRadius": 30, ZONE+"foodMultiplier": 3},
    "obstacles": {"rules.buildingsEnabled": "true", "rules.buildingDecaySeconds": 90,
                  "rules.buildingSweepInterval": 10, "manager.spawnRadius": 48},
    "depletion": {ZONE+"foodMultiplier": 0, ZONE+"foodStartSeconds": 120,
                  ZONE+"foodActiveSeconds": 180, ZONE+"foodInactiveSeconds": 120},
    "shortage": {ZONE+"foodMultiplier": 0.1, ZONE+"foodRadius": 240},
    "return": {"manager.spawnRadius": 150, "rules.nightHomeRate": 100,
               "rules.nightStart": 0.55, "rules.nightEnd": 0.25},
}


def trials(out, populations, seconds, repeats):
    for n in populations:
        for case, changes in CASES.items():
            shared = {"manager.maxPopulation": n, "scenario.colonyCount": 1,
                      "scenario.foundersPerColony": n, "debug.perfColumnsEnabled": "true", **changes}
            for enabled in ("false", "true"):
                overrides = {**shared, "rules.spatialMemoryEnabled": enabled}
                yield ["bash", "tools/headless_run.sh", "--out", (out / str(n) / case / enabled).as_posix(),
                       "--arm", "control", "--seconds", str(seconds), "--replicates", str(repeats),
                       "--meta", "--set", ";".join(f"{k}={v}" for k, v in overrides.items())]


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--population", action="append", type=int, choices=POPULATIONS)
    parser.add_argument("--seconds", type=int, default=1200)
    parser.add_argument("--replicates", type=int, default=3)
    parser.add_argument("--run", action="store_true")
    args = parser.parse_args()
    for command in trials(args.out, args.population or POPULATIONS, args.seconds, args.replicates):
        print(shlex.join(command), flush=True)
        if args.run:
            command[0] = bash_command()
            subprocess.run(command, check=True)
