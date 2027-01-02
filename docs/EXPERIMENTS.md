# Background simulation experiments

Use `tools/headless_run.sh` for each group. It runs one Unity editor process per replicate with `-batchmode -nographics` and `HeadlessSimulation.Run`. No shared seed is imposed. Keep every output under a fresh local `runs/` directory. Keep an explicit record of the revision, local changes, scene, overrides, and hypothesis for comparisons.

## Prepare a worker

- Use Unity 6000.7.1f1, Bash and Python 3. On Windows use Git Bash. `PYTHON` can select a working interpreter when the Windows Store alias shadows Python.
- Unity locks the project. When the main editor is open, run from a separate snapshot of the current files on disk. Include `Assets` with metadata, `Packages`, `ProjectSettings` and `tools`. Copy any required local package dependencies. Leave the main editor open.
- Start from a fresh directory or a worker you know has the same code and settings. Do not copy `Temp`, locks, logs or previous outputs. Allow time for the initial asset import. Keep concurrent Unity processes in separate project directories.
- Retire old workers with manual startup patches. Never inject `IOMainPrefab`, a network host, a camera or a player into the experiment. Keep the system volume and foreground editor settings unchanged.

## Smoke check before a long series

```bash
export UNITY_PATH="C:/Program Files/Unity/Hub/Editor/6000.7.1f1/Editor/Unity.exe"
BASE="manager.useSavedBrain=false;scenario.colonyCount=2;scenario.foundersPerColony=10;rules.armKnowledgeBlindFraction=0;debug.behaviourDescriptorsEnabled=true;debug.colonySpeechTableEnabled=true"
bash tools/headless_run.sh --out runs/smoke_01 --seconds 60 --wall 600 --meta --set "$BASE"
python3 tools/unity_summary.py runs/smoke_01/unity_r000.log
```

1. Check the wrapper exit code, `[HeadlessSimulation] simulation_only:` and the replicate completion line. The wrapper stops on the first failed launch or missing confirmation. Use a fresh output directory when retrying.
2. Check `r000_bench_meta.json` for `mode=simulation_only`, `graphics_api=Null`, the requested overrides, effective rules and simulated time. Check world and colony rows in `r000_simulation_log_*.csv`. Confirm a population actually started. A late extinction can be a valid result.
3. Listen for silence without changing system volume. A camera, audio source, listener, canvas, network manager, speech playback or label feed at either isolation check fails the run. The runner also checks the listener mute during play. Investigate failures from the Unity log before extending the series.
4. Save the raw logs, metadata and analysis locally. Publish selected findings separately when requested. A worker copy writes paths relative to its working directory. Use an absolute `--out` to keep results in the main project's local `runs/`.

## Speech example

```bash
set -e
BASE="$BASE;rules.speechEnergyCost=0.1"
for group in control speech_muted speech_shuffled; do
  extra=""
  case "$group" in
    speech_muted) extra=";rules.armSpeechMutedFraction=1" ;;
    speech_shuffled) extra=";rules.armSpeechShuffledFraction=1" ;;
  esac
  bash tools/headless_run.sh --out "runs/cheap_01/$group" --seconds 1800 \
    --replicates 3 --meta --set "$BASE$extra"
done
```

The speech bus still delivers tokens, accounts for energy and records listener responses. Only the experimental rules change these signals. `--arm control` and `--arm null_policy` reset arm fractions, so omit them for fraction-based ablations. Compare independent worlds at the same horizon. Repeat the baseline when switching from a local host to offline runs since the player and viewer can affect the world.

## Runtime contract

`Assets/Scenes/Main_game 1/FirstAct.unity` is the default. The editor keeps the source hierarchy inactive and copies the manager, object registry, map, and authored day and wind components into the in-memory scene. Alternate scenes need exactly one manager, object system and map. The agent template keeps the motor and its adapter. `ExperimentWorld` starts the registry, map and food index. `EntityManager.Update` drives simulation time, population, learning and ecology. The day phase uses the simulation clock. The original assets stay unchanged.

The worker skips the game bootstrap, menu, networking, player, input handlers, UI, audio services, speech synthesis, labels, graphical agent prefabs, view pools and replication. Each replicate uses its own `rNNN_world/` for brain and debug storage. The runner moves CSV and JSON logs to the output root with a replicate prefix. To request a saved brain, stage the intended files in that replicate's `brains/` subdirectory before launching.

Use `--ecology` for [ecological runs](ECOLOGY_EXPERIMENTS.md). It enables life events and life levers. Ordinary runs disable life levers unless overridden. See [metrics](simulation_log.md) and [benchmarks](BENCHMARKS.md). Only use `--rendered` or `bench_run.py --group rendered` for an explicit interactive benchmark with a display and a scene set up for interactive startup.
