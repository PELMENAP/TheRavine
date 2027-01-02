#!/usr/bin/env bash
set -euo pipefail

usage() {
  cat <<'USAGE'
Usage: tools/headless_run.sh --out DIR (--seconds S | --ticks N) [options]

Runs only the offline simulation (no audio, player, UI or network), one Unity process per replicate, then
runs tools/simlog_analyze.py over the logs of each replicate.

Required:
  --out DIR           output directory (created if missing)
  --seconds S         stop when SimulationClock reaches S simulated seconds
  --ticks N           stop after N frames; either or both of --seconds / --ticks

Options:
  --replicates N      number of independent runs (default 1)
  --scene PATH        scene asset path (default Assets/Scenes/Main_game 1/FirstAct.unity)
  --rules PATH        SimulationRules asset path (default: the one assigned in the scene)
  --scenario PATH     override the ExperimentScenario assigned in the scene
  --arm NAME          force control or null_policy for civil colonies, using fresh brains
  --fps N             fixed frame rate of simulated time (default 30)
  --wall S            fail a replicate after S wall-clock seconds (default: no limit)
  --set LIST          benchmark overrides "scope.property=value;..." (scope: manager, rules, scenario, debug), applied to
                      the EntityManager, a temporary rules copy and a temporary scenario; never to committed assets
  --ecology           record metadata and life events with life levers on (explicit --set wins)
  --meta              also write r<replicate>_bench_meta.json: editor, hardware and memory facts of the run
  --rendered FILE     keep the graphics device (no -batchmode / -nographics) and let the dashboard write the render
                      scale 1.0 / 0.5 comparison to FILE (suffix r<replicate>_ added); needs a display and a GPU
  --render-warmup S   unscaled seconds before the comparison starts (default 30)
  --no-analyze        skip tools/simlog_analyze.py
  -h, --help          this text

Environment:
  UNITY_PATH          path to the Unity editor executable (required)
  PYTHON              Python 3 interpreter for analysis (auto-detected if unset)

Output files are named r<replicate>_<original name>. Replicates share no seed:
each run draws its own randomness.
USAGE
}

fail() {
  echo "headless_run: $*" >&2
  exit 2
}

out=""
seconds=""
ticks=""
replicates=1
scene=""
rules=""
scenario=""
arm=""
fps=""
wall=""
analyze=1
set=""
meta=0
ecology=0
rendered=""
render_warmup=""

while [ $# -gt 0 ]; do
  case "$1" in
    -h|--help) usage; exit 0 ;;
    --out) [ $# -ge 2 ] || fail "--out needs a value"; out="$2"; shift 2 ;;
    --seconds) [ $# -ge 2 ] || fail "--seconds needs a value"; seconds="$2"; shift 2 ;;
    --ticks) [ $# -ge 2 ] || fail "--ticks needs a value"; ticks="$2"; shift 2 ;;
    --replicates) [ $# -ge 2 ] || fail "--replicates needs a value"; replicates="$2"; shift 2 ;;
    --scene) [ $# -ge 2 ] || fail "--scene needs a value"; scene="$2"; shift 2 ;;
    --rules) [ $# -ge 2 ] || fail "--rules needs a value"; rules="$2"; shift 2 ;;
    --scenario) [ $# -ge 2 ] || fail "--scenario needs a value"; scenario="$2"; shift 2 ;;
    --arm) [ $# -ge 2 ] || fail "--arm needs a value"; arm="$2"; shift 2 ;;
    --fps) [ $# -ge 2 ] || fail "--fps needs a value"; fps="$2"; shift 2 ;;
    --wall) [ $# -ge 2 ] || fail "--wall needs a value"; wall="$2"; shift 2 ;;
    --set) [ $# -ge 2 ] || fail "--set needs a value"; set="$2"; shift 2 ;;
    --ecology) ecology=1; meta=1; shift ;;
    --meta) meta=1; shift ;;
    --rendered) [ $# -ge 2 ] || fail "--rendered needs a value"; rendered="$2"; shift 2 ;;
    --render-warmup) [ $# -ge 2 ] || fail "--render-warmup needs a value"; render_warmup="$2"; shift 2 ;;
    --no-analyze) analyze=0; shift ;;
    *) usage >&2; fail "unknown argument: $1" ;;
  esac
done

[ -n "$out" ] || { usage >&2; fail "--out is required"; }
[ -n "$seconds$ticks" ] || { usage >&2; fail "--seconds or --ticks is required"; }
case "$replicates" in ''|*[!0-9]*) fail "--replicates must be a positive integer" ;; esac
[ "$replicates" -ge 1 ] || fail "--replicates must be a positive integer"
case "$arm" in ''|control|null_policy) ;; *) fail "--arm must be control or null_policy" ;; esac
[ -n "${UNITY_PATH:-}" ] || fail "UNITY_PATH is not set"
if [[ "$OSTYPE" == msys* ]]; then
  UNITY_PATH="$(cygpath -u "$UNITY_PATH")"
  # MSYS otherwise treats semicolon-separated overrides as a path list.
  export MSYS2_ARG_CONV_EXCL="${MSYS2_ARG_CONV_EXCL:+$MSYS2_ARG_CONV_EXCL;}manager.;rules.;scenario.;debug."
fi
[ -x "$UNITY_PATH" ] || fail "UNITY_PATH is not executable: $UNITY_PATH"

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
mkdir -p "$out"
out="$(cd "$out" && pwd)"

if [ "$analyze" -eq 1 ]; then
  if [ -z "${PYTHON:-}" ]; then
    PYTHON=python3
    python3 -c 'import sys; sys.exit(sys.version_info.major != 3)' 2>/dev/null || PYTHON=python
  fi
  "$PYTHON" -c 'import sys; sys.exit(sys.version_info.major != 3)' || fail "set PYTHON to a Python 3 interpreter"
fi

for ((i = 0; i < replicates; i++)); do
  tag="$(printf 'r%03d' "$i")"
  if [ -e "$out/unity_$tag.log" ] || [ -e "$out/${tag}_world/debug" ] ||
     [ -e "$out/${tag}_bench_meta.json" ] || compgen -G "$out/${tag}_simulation_log_*.csv" >/dev/null; then
    fail "replicate $tag already exists, use a fresh --out directory"
  fi
done

if [ "$ecology" -eq 1 ]; then
  set="debug.lifeLogEnabled=true;rules.lifeLeversEnabled=true${set:+;$set}"
fi

status=0
for ((i = 0; i < replicates; i++)); do
  if [ -n "$rendered" ]; then
    args=(-projectPath "$root" -logFile "$out/unity_r$(printf '%03d' "$i").log")
  else
    args=(-batchmode -nographics -projectPath "$root" -logFile "$out/unity_r$(printf '%03d' "$i").log")
  fi
  args+=(-executeMethod HeadlessSimulation.Run
        -simOut "$out" -simReplicates 1 -simFirstReplicate "$i")
  [ -z "$set" ] || args+=(-simSet "$set")
  [ "$meta" -eq 0 ] || args+=(-simMeta 1)
  if [ -n "$rendered" ]; then
    args+=(-benchRenderOut "$(dirname "$rendered")/r$(printf '%03d' "$i")_$(basename "$rendered")")
    [ -z "$render_warmup" ] || args+=(-benchRenderWarmup "$render_warmup")
  fi
  [ -z "$seconds" ] || args+=(-simSeconds "$seconds")
  [ -z "$ticks" ] || args+=(-simTicks "$ticks")
  [ -z "$scene" ] || args+=(-simScene "$scene")
  [ -z "$rules" ] || args+=(-simRules "$rules")
  [ -z "$scenario" ] || args+=(-simScenario "$scenario")
  [ -z "$arm" ] || args+=(-simArm "$arm")
  [ -z "$fps" ] || args+=(-simFps "$fps")
  [ -z "$wall" ] || args+=(-simWallSeconds "$wall")

  echo "headless_run: replicate $i"
  tag="$(printf 'r%03d' "$i")"
  if ! "$UNITY_PATH" "${args[@]}"; then
    fail "replicate $i failed, see $out/unity_$tag.log"
  fi
  if [ -z "$rendered" ] && ! grep -Fq '[HeadlessSimulation] simulation_only:' "$out/unity_$tag.log"; then
    fail "replicate $i did not confirm isolation, see $out/unity_$tag.log"
  fi
  compgen -G "$out/${tag}_simulation_log_*.csv" >/dev/null || fail "missing simulation log for $tag"
  if [ "$meta" -eq 1 ] && [ ! -s "$out/${tag}_bench_meta.json" ]; then
    fail "missing metadata for $tag"
  fi
done

if [ "$analyze" -eq 1 ]; then
  for ((i = 0; i < replicates; i++)); do
    tag="r$(printf '%03d' "$i")"
    log="$(ls "$out/${tag}_simulation_log_"*.csv 2>/dev/null | head -n 1 || true)"
    [ -n "$log" ] || continue
    stamp="${log##*simulation_log_}"
    stamp="${stamp%.csv}"
    extra=()
    [ ! -f "$out/${tag}_behaviour_descriptors_${stamp}.csv" ] || descriptors="$out/${tag}_behaviour_descriptors_${stamp}.csv"
    [ ! -f "$out/${tag}_life_log_${stamp}.csv" ] || extra+=(--life "$out/${tag}_life_log_${stamp}.csv")
    [ ! -f "$out/${tag}_behaviour_motifs_${stamp}.csv" ] || extra+=(--motifs "$out/${tag}_behaviour_motifs_${stamp}.csv")
    [ ! -f "$out/${tag}_speech_tables_${stamp}.csv" ] || extra+=(--speech-tables "$out/${tag}_speech_tables_${stamp}.csv")
    if ! "$PYTHON" "$root/tools/simlog_analyze.py" "$log" ${descriptors:+"$descriptors"} ${extra[@]+"${extra[@]}"} > "$out/${tag}_analysis.txt"; then
      echo "headless_run: analysis of replicate $i failed" >&2
      status=1
    fi
    unset descriptors
  done
fi

exit "$status"
