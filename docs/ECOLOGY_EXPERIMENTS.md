# Ecological experiments

In Edit Mode, **Tools > TheRavine > Apply Recommended Settings** saves the experimental
energy and selection settings to the main `SimulationRules.asset` with Undo. It enables gameplay systems,
restores disabled founder counts and clears stress, task and speech masks. Saved world switches still apply at load.
The preset includes health, food web and life density settings. It leaves species lists and world assets intact.

Use **Tools > TheRavine > Setup > Initialize All Content** to regenerate world objects, founder buildings and biosphere content.
The world step builds blocks and rocks before recipes, then devices before the trade hub. It retires obsolete loose rocks.
Buildings enables buildings and shelters. Biosphere replaces cell species, appends missing critters and updates trees.
Each step is available separately. Generators save as they go. An error stops the batch without rolling back earlier writes.
Run **Validation > Validate All** for the item pipeline and lore coverage. **Validate And Fix** only repairs item data.

For isolated comparisons, start from the original asset and use the copy generator below.

Use Unity 6000.7.1f1. The generator copies the checked-in rules via AssetDatabase and refuses to replace an existing candidate.
The wrapper's `--ecology` selects life events, metadata and life levers. Explicit overrides win.

```bash
export UNITY_PATH=/path/to/6000.7.1f1/Editor/Unity
tools/headless_run.sh --out /tmp/ravine-base --ecology --seconds 120 --set 'rules.soilReturnFraction=0'
"$UNITY_PATH" -batchmode -nographics -projectPath "$PWD" -executeMethod HeadlessSimulation.GenerateEcology -quit
tools/headless_run.sh --out /tmp/ravine-candidate --ecology --seconds 120 --rules Assets/Scripts/EntitySystem/AI/SelectionCandidate.asset
python3 tools/ecology_search.py /tmp/ravine-arms --matrix --dry-run
python3 tools/ecology_search.py /tmp/ravine-arms --matrix
python3 tools/ecology_search.py /tmp/ravine-smoke --size 2 --reps 1 --seconds 120 --generations 2
python3 tools/ecology_search.py /tmp/ravine-smoke --size 2 --reps 1 --seconds 120 --generations 2 --replay
python3 tools/ecology_search.py /tmp/ravine-search --size 8 --reps 3 --seconds 3600 --generations 4
python3 -m unittest discover -s tools -p test_ecology.py
```

Add one `--holdout` per unseen Unity scene containing an EntityManager. Each finalist runs four times as long there.
Repeat the same command to resume. Each repetition has a separate Unity process, input, exit status, metadata and CSV files.
A directory with incomplete records is reported as failed. Use a fresh output directory for a new experiment.
`--replay` checks the saved ranking against the original logs. The search seed controls proposals only.
The matrix includes the serialized control, the zero-return ecological reference, individual interventions and combinations.
Mutations use only the four continuous fields listed by `--dry-run`.
Rank by failure count, worst score, then mean. The reported standard error needs at least two scores.
Each of the six objectives contributes at most one sixth. Missing observations contribute zero and stay null.
The survival denominator contains offspring old enough to have reached maturity by the last sample.
Winter recovery compares the first winter and following nonwinter samples. Root count per cell measures diversity.
Generation depth is normalized to three. Time free excludes eating. Net fuel benefit deducts the loaded leg's basal and movement costs.
The score subtracts absolute window residuals and subsidy flows divided by initial stock and one point for saturation.
Extinct runs start at minus one. Results are experimental and do not write back to the control.

The metadata contains the final effective rules, applied world and law multipliers, system flags, simulation clock step, population format version,
agent trips and metabolic cohorts. Cohorts are grouped by juvenile, adult and senescent, then by caste enum. `fillSeconds / seconds` gives mean fill.
`renderedCells` is minus one without a renderer. `stock_detritus` is included in `stock_cells`. `fuel_burn` transfers reserve to heat internally.

`WarmthField` stores heat and optional fuel by full grid coordinates. `fuelBurnPerSecond` above zero stores fuel at delivery.
  `EntityManager.DecayWarmth` decays old heat and then burns a bounded amount per occupied fuel site.
  `Exchange` tracks the contribution of fuel to a draw in proportion to its share of the heat. Passive emission remains separate.
  `ColonyTaskBoard` uses the heat expected at `fuelDeliverySeconds`.
  `EatCommand` keeps a pending portion in the world stock. Only accepted intake earns credit. Cancellation releases the claim and returns the remainder to decay.
  `mealForecastSeconds` above zero limits estimated absorption for hunger and rest.
