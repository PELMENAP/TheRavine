import contextlib
import csv
import io
import json
from pathlib import Path
import tempfile
import unittest

import ecology_search as search
from simlog_analyze import energy_audit


class Audit(unittest.TestCase):
    def test_partial_log(self):
        rows = [dict(scope='world', stock_total='7', fuel_units='0'),
                dict(scope='colony', stock_total='100'),
                dict(scope='world', stock_total='9', fuel_units='0', flow_inflow='3', flow_outflow='1')]
        result = energy_audit(rows)
        self.assertEqual(result['absolute_stock_error'], 0)
        self.assertEqual(result['fuel_units'], 0)
        self.assertIsNone(result['meal_raw'])
        rows[-1]['flow_inflow'] = ''
        self.assertIsNone(energy_audit(rows)['absolute_stock_error'])


def fixture(folder, params, seconds, scene):
    # Synthetic telemetry only. No Unity model or estimates of ecological performance.
    rules = dict(params, juvenileTime=60, objectFuelHeatPerUnit=8)
    run = dict(bound=True, effectiveRules=json.dumps(rules), trips=[dict(cost=1, seconds=30)],
               usefulFuel=2, streamOverflows=0, tripOverflow=0, heatSaturation=0, biosphere=True,
               maxGeneration=3, cellLineages=2)
    search.save(folder / "r000_bench_meta.json", {"runtime": run})
    (folder / "r000_life_log_fixture.csv").write_text(
        "event,time_s,agent_id,parent_id\nbirth,0,1,\nbirth,1,2,1\nbirth,2,3,1\ndeath,4,3,\n")
    row = dict(scope="world", flow_clamp_gain=0, flow_critter_seed=0, cell_reseed_energy=0,
               bird_born=0, bird_died=0, wild_born=0, wild_immigration=0, alive=2, stock_total=100, cell_count=4, eat_s=1, move_s=2, rest_s=1,
               other_s=1, ledger_residual=0, flow_spawn_start=0, flow_child_start=0,
               fruit_external=0, population_capped=0, bird_saturation=0, time_s=1, winter=1)
    with (folder / "r000_simulation_log_fixture.csv").open("w") as f:
        writer = csv.DictWriter(f, fieldnames=row)
        writer.writeheader()
        writer.writerow(row)
        writer.writerow(dict(row, time_s=seconds, winter=0, eat_s=params["digestRateActive"]))
    return 0


class Selection(unittest.TestCase):
    def test_descendants_resume_and_replay(self):
        with tempfile.TemporaryDirectory() as out:
            args = [out, "--seconds", "100", "--size", "2", "--reps", "2"]
            self.assertEqual(search.main(args, fixture), 0)
            ranked = search.load(Path(out) / "gen1.json")
            self.assertTrue(all(c["parent"] for c in ranked))
            self.assertEqual(ranked[0]["runs"][0]["metrics"]["adult"], .5)
            self.assertEqual(len(list(Path(out).glob("*/exit.json"))), 8)
            self.assertEqual(search.main(args, self.fail), 0)
            self.assertEqual(search.main(args + ["--replay"], self.fail), 0)

    def test_disabled_system_and_no_trips_are_missing(self):
        with tempfile.TemporaryDirectory() as out:
            folder = Path(out)
            fixture(folder, search.FIRST, 100, "")
            path = folder / "r000_bench_meta.json"
            meta = search.load(path)
            meta["runtime"].update(biosphere=False, trips=[])
            search.save(path, meta)
            data = search.measure(folder)
            self.assertIsNone(data["metrics"]["trip"])
            self.assertIsNone(data["cells"])
            self.assertIsNone(data["metrics"]["persistence"])
            self.assertIsNone(data["metrics"]["diversity"])

    def test_missing_and_failed(self):
        self.assertIsNone(search.ratio(3, 0))
        with tempfile.TemporaryDirectory() as out:
            result = search.evaluate(Path(out) / "failed", {}, 10, "", False, lambda *_: 7)
            self.assertIsNone(result["score"])
            self.assertIn("7", result["error"])

    def test_no_mutating_subsidies_or_control(self):
        with self.assertRaises(ValueError):
            search.mutate(dict(search.FIRST, birdStart=100), None)
        with contextlib.redirect_stderr(io.StringIO()), self.assertRaises(SystemExit):
            search.main([str(search.ROOT / search.CONTROL)])
