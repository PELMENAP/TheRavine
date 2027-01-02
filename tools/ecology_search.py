"""Offline selection. Each run owns a new directory. No writes to Unity assets."""
import argparse
import csv
import json
import math
from pathlib import Path
import random
import statistics
import subprocess

from experiment_runner import bash_command

ROOT = Path(__file__).resolve().parents[1]
CONTROL = "Assets/Scripts/EntitySystem/AI/SimulationRules.asset"
BOUNDS = {"digestRateActive": (1.2, 2.4), "warmthDecayPerSecond": (.01, .15),
          "heldObjectSpeedMul": (.5, .9), "fuelBurnPerSecond": (.2, 2.)}
FIRST = dict(digestRateActive=1.8, warmthDecayPerSecond=.0231, heldObjectSpeedMul=.75, fuelBurnPerSecond=.8)
BASE = dict(biosphereEnabled=True, soilReturnFraction=0)
ECO = dict(BASE, biosphereReseedRate=0, mealForecastSeconds=10, cellSelection=True,
           wildBirths=True, birdEcology=True, birdDispersal=True)
ARMS = {"control": {}, "base": BASE, "disabled": dict(BASE, biosphereEnabled=False),
        **{k: dict(BASE, **{k: v}) for k, v in FIRST.items()},
        "birds": dict(BASE, birdEcology=True),
    "birds_transport": dict(BASE, birdEcology=True, birdDispersal=True),
    "no_reseed": dict(BASE, biosphereReseedRate=0),
        "forecast": dict(BASE, mealForecastSeconds=10),
        "selection": dict(BASE, cellSelection=True),
        "wild": dict(BASE, wildBirths=True),
        **{f"soil{n}": dict(BASE, soilReturnFraction=.25, soilPerDepletion=n) for n in (800, 400)},
        "without_transport": dict(ECO, **FIRST, birdDispersal=False),
        "combined": dict(ECO, **FIRST)}


def save(path, data):
    tmp = path.with_suffix(".tmp")
    tmp.write_text(json.dumps(data, indent=2, allow_nan=False, sort_keys=True) + "\n")
    tmp.replace(path)


def load(path):
    return json.loads(path.read_text())


def read_csv(folder, kind):
    path, = folder.glob(f"r000_{kind}_*.csv")
    with path.open(encoding="utf-8-sig", newline="") as stream:
        return list(csv.DictReader(stream))


def number(value):
    x = float(value)
    if not math.isfinite(x):
        raise ValueError("nonfinite reading")
    return x


def ratio(a, b):
    return min(1., max(0., a / b)) if b > 0 else None


def measure(folder):
    run = load(folder / "r000_bench_meta.json")["runtime"]
    if not run["bound"]:
        raise ValueError("unbound rules")
    rules = json.loads(run["effectiveRules"])
    world = [r for r in read_csv(folder, "simulation_log") if r["scope"] == "world"]
    if len(world) < 2:
        raise ValueError("need two world samples")
    end = number(world[-1]["time_s"])
    alive = number(world[-1]["alive"])
    maturity = number(rules["juvenileTime"])
    births, deaths = {}, {}
    for row in read_csv(folder, "life_log"):
        t = number(row["time_s"])
        if t > end:
            continue
        if row["event"] == "birth" and row["parent_id"]:
            births[row["agent_id"]] = (t, row["parent_id"])
        if row["event"] == "death":
            deaths[row["agent_id"]] = t
    eligible = [i for i, (t, _) in births.items() if end - t >= maturity]
    survivors = sum(deaths.get(i, end) - births[i][0] >= maturity for i in eligible)
    recoveries = []
    winter = None
    for row in world:
        if int(row["winter"]):
            if winter is None:
                winter = number(row["alive"])
        elif winter is not None:
            if winter > 0:
                recoveries.append(ratio(number(row["alive"]), winter))
            winter = None

    def total(key, rows=world):
        return math.fsum(number(row[key]) for row in rows)

    seconds = sum(total(k) for k in ("eat_s", "rest_s", "move_s", "other_s"))
    trips = run["trips"]
    costs = sum(number(t["cost"]) for t in trips)
    duration = [number(t["seconds"]) for t in trips if number(t["seconds"]) > 0]
    net = number(run["usefulFuel"]) - costs
    observed = len(trips) if run["tripOverflow"] == 0 else 0
    stock = number(world[0]["stock_total"])
    residual = sum(abs(number(r["ledger_residual"])) for r in world)
    subsidy = sum(total(k, world[1:]) for k in ("flow_spawn_start", "flow_child_start", "fruit_external",
                                                   "cell_reseed_energy", "flow_critter_seed", "flow_clamp_gain"))
    capped = total("population_capped") + total("bird_saturation") + run["streamOverflows"] + run["tripOverflow"] + run["heatSaturation"]
    cells = number(world[-1]["cell_count"]) if run["biosphere"] else None
    metrics = dict(adult=ratio(survivors, len(eligible)),
                   winter=min(recoveries, default=None),
                   persistence=ratio(run["maxGeneration"], 3) if run["biosphere"] and cells else None,
                   diversity=ratio(run["cellLineages"], cells) if run["biosphere"] else None,
                   time_free=ratio(seconds - total("eat_s"), seconds),
                   trip=ratio(net, observed * number(rules["objectFuelHeatPerUnit"])))
    # Fixed number of objectives. Missing observations contribute nothing.
    score = sum(v for v in metrics.values() if v is not None) / len(metrics)
    penalty = (residual + subsidy) / stock if stock > 0 else 1.
    extinct = alive <= 0 or (run["biosphere"] and cells <= 0)
    return dict(metrics=metrics, score=(-1. if extinct else score) - penalty - int(capped > 0),
                extinct=extinct, residual=residual, subsidies=subsidy, saturation=capped,
                births=len(births), eligible=len(eligible), adults=survivors, alive=alive, cells=cells,
                median_trip=statistics.median(duration) if duration else None,
                decay_fit=math.log(2) / statistics.median(duration) if duration else None,
                net_per_trip=net / observed if observed else None,
                systems={k: run.get(k) for k in ("biosphere", "critters", "systems")},
                oldest_generation=run["maxGeneration"] if cells else None,
                no_auto_reseed=rules.get("biosphereReseedRate") == 0 and total("cell_reseed_energy") == 0,
                bird_births=total("bird_born"), bird_deaths=total("bird_died"),
                wild_births=total("wild_born"), immigration=total("wild_immigration"),
                effective={k: rules.get(k) for k in (*FIRST, *ECO, "soilPerDepletion", "basalEnergyDrain",
                           "digestEffActive", "digestRateRest", "objectFuelHeatPerUnit", "biosphereFoundersPerChunk")},
                world=run.get("worldVariance"), laws=run.get("codex"))


def mutate(parent, rng):
    result = {}
    if parent.keys() != BOUNDS.keys():
        raise ValueError("unexpected mutation axes")
    for key, (lo, hi) in BOUNDS.items():
        value = number(parent[key])
        if not lo <= value <= hi:
            raise ValueError(key)
        result[key] = round(max(lo, min(hi, rng.gauss(value, (hi - lo) / 8))), 7)
    return result


def launch(folder, params, seconds, scene):
    overrides = [f"rules.{k}={str(v).lower()}" for k, v in params.items()]
    cmd = [bash_command(), "tools/headless_run.sh", "--out", folder.resolve().as_posix(), "--rules", CONTROL,
           "--ecology", "--no-analyze", "--seconds", str(seconds), "--set", ";".join(overrides)]
    if scene:
        cmd.extend(["--scene", scene])
    with (folder / "process.log").open("x") as log:
        return subprocess.run(cmd, cwd=ROOT, stdout=log, stderr=subprocess.STDOUT).returncode


def evaluate(folder, params, seconds, scene, replay, runner):
    marker = folder / "exit.json"
    if folder.is_symlink():
        raise ValueError("refusing symlinked run")
    if not folder.exists() and not replay:
        folder.mkdir()
        save(folder / "input.json", dict(params=params, seconds=seconds, scene=scene))
        try:
            save(marker, runner(folder, params, seconds, scene))
        except OSError as exc:
            save(marker, str(exc))
    try:
        if load(folder / "input.json") != dict(params=params, seconds=seconds, scene=scene):
            raise ValueError("run input changed")
        code = load(marker)
        if code != 0:
            raise ValueError(f"runner exit {code}")
        result = measure(folder)
        for key, value in params.items():
            effective = result["effective"].get(key)
            if effective is None or not math.isclose(number(effective), number(value), rel_tol=1e-5, abs_tol=1e-7):
                return dict(result, error=f"effective {key}={effective}, requested {value}", score=None)
        return result
    except (OSError, ValueError, KeyError, TypeError, IndexError, csv.Error) as exc:
        return dict(error=str(exc), score=None)


def rank(rows):
    for row in rows:
        scores = [run["score"] for run in row["runs"] if run["score"] is not None]
        row.update(failed=len(row["runs"]) - len(scores), worst=min(scores, default=None),
                   mean=statistics.mean(scores) if scores else None,
                   se=statistics.stdev(scores) / math.sqrt(len(scores)) if len(scores) >= 2 else None)
    return sorted(rows, key=lambda x: (x["failed"], -(x["worst"] or 0), -(x["mean"] or 0), x["id"]))


def main(argv=None, runner=launch):
    parser = argparse.ArgumentParser()
    parser.add_argument("out", type=Path)
    for name, value in (("size", 8), ("reps", 3), ("seconds", 3600), ("generations", 2), ("seed", 42)):
        parser.add_argument("--" + name, type=int, default=value)
    parser.add_argument("--scene", default="")
    parser.add_argument("--holdout", action="append", default=[])
    mode = parser.add_mutually_exclusive_group()
    for flag in ("dry-run", "replay"):
        mode.add_argument("--" + flag, action="store_true")
    parser.add_argument("--matrix", action="store_true")
    a = parser.parse_args(argv)
    if min(a.size, a.reps, a.seconds, a.generations) < 1:
        parser.error("positive counts required")
    if len(set(a.holdout)) != len(a.holdout):
        parser.error("duplicate holdout")
    if a.scene in a.holdout or "Assets/Scenes/Main_game 1/FirstAct.unity" in a.holdout and not a.scene:
        parser.error("holdouts must be unseen")
    out = a.out.resolve()
    if out == ROOT or (ROOT / "Assets") in (out, *out.parents):
        parser.error("use an experiment directory outside Assets")
    config = {k: v for k, v in vars(a).items() if k not in ("out", "dry_run", "replay")}
    if a.matrix and a.holdout:
        parser.error("holdouts apply to selection only")
    if a.dry_run:
        print(json.dumps(dict(config=config, first=ARMS if a.matrix else FIRST, bounds=BOUNDS), indent=2))
        return 0
    manifest = out / "manifest.json"
    if manifest.exists():
        if load(manifest) != config:
            parser.error("manifest differs")
    elif a.replay or out.exists() and any(out.iterdir()):
        parser.error("missing manifest or nonempty output")
    else:
        out.mkdir(parents=True, exist_ok=True)
        save(manifest, config)
    rng = random.Random(a.seed)
    parents = []
    failures = 0

    def batch(candidates, tag, duration, scene):
        nonlocal failures
        path = out / (tag + ".json")
        for c in candidates:
            c["runs"] = []
            for r in range(a.reps):
                folder = out / f"{tag}_{c['id']}_r{r:03}"
                result = evaluate(folder, c["params"], duration, scene, a.replay, runner)
                c["runs"].append(result)
                failures += int(result["score"] is None)
        ranked = rank(candidates)
        if a.replay:
            if ranked != load(path):
                raise ValueError(f"ranking differs: {tag}")
        else:
            save(path, ranked)
        print(tag, [(c["id"], c["mean"], c["worst"], c["failed"]) for c in ranked])
        return [c for c in ranked if not c["failed"] and any(
            not r["extinct"] and any(v is not None for v in r["metrics"].values()) for r in c["runs"])]

    if a.matrix:
        batch([dict(id=k, parent=None, params=v) for k, v in ARMS.items()], "matrix", a.seconds, a.scene)
    else:
        for g in range(a.generations):
            candidates = []
            for i in range(a.size):
                parent = parents[i % len(parents)] if parents else None
                genes = FIRST if g == i == 0 else mutate(parent["genes"] if parent else FIRST, rng)
                candidates.append(dict(id=f"g{g}c{i}", parent=parent["id"] if parent else None,
                                       genes=genes, params=dict(ECO, **genes)))
            parents = batch(candidates, f"gen{g}", a.seconds, a.scene)[:max(1, a.size // 4)]
            if not parents:
                print("No viable parents")
                return 1
        for j, scene in enumerate(a.holdout):
            batch(parents, f"holdout{j}", a.seconds * 4, scene)
    return int(bool(failures))


if __name__ == "__main__":
    raise SystemExit(main())
