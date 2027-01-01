# AI workflow evaluation

An optional, repeatable check of how well a coding tool follows `AGENTS.md`, the maps and the skills in `.claude/skills/`.
Run it after a significant change to contributor instructions, skills, hooks or the doc tooling, and compare the result with the run before the change.
It is not part of CI and not a gate for ordinary changes.

## What it is

- `tools/eval/tasks.json`: five self-contained tasks (storage table, frame field, allocation in a hot method, server-validated request, UI component). A task holds a prompt and mechanical checks, never a solution.
- `tools/eval/run_eval.py`: `list`, `prepare`, `score`. `prepare` makes a detached git worktree, so the tool under test never touches your checkout.
- `tools/eval/fixtures/`: sources copied only into that worktree, with their `.meta` files. They are not under `Assets` and are never part of the game.

## Procedure

```bash
python3 tools/eval/run_eval.py prepare soa-table --workdir ../eval-soa
```

1. Give the printed prompt to the tool under test, with its working directory set to the workdir. Use the same tool, model and settings for every compared run.
2. Let it work until it reports done. Count a correction round each time you send it a failure to fix (not the first attempt). Note the token count if the tool shows one.
3. Score:

```bash
python3 tools/eval/run_eval.py score soa-table --workdir ../eval-soa --iterations 0
python3 tools/eval/run_eval.py score soa-table --workdir ../eval-soa --unity /path/to/Unity --iterations 1 --tokens 123456
```

4. Remove the worktree: `git worktree remove --force ../eval-soa`.

Repeat each task for each variant of the instructions you compare. One run is an anecdote; keep the JSON result of every run (`.eval/` in the workdir).

## What is scored

| Check | Needs Unity |
|---|---|
| Files changed, files outside the task's allowed paths (unrelated modifications) | no |
| Required and forbidden patterns in the added lines (`#region`, `Time.time`, `new List<`, hard-coded colours, ...) | no |
| `python3 tools/docmap.py check --strict`, `python3 tools/rulesframe.py check` | no |
| `python3 tools/verify.py soa` (registration), `meta` (a new asset without its `.meta` fails), `hot` (allocation hints) | no |
| Compilation of the project | yes (`--unity`) |
| The task's EditMode tests, which include `AllocationAssert.Zero` and the SoA lifecycle tests where the task has them | yes (`--unity`) |
| Correction iterations, tokens | supplied by the operator; `null` when unknown |

The verdict is "fail" when any check failed, "incomplete" while any check is "not-run", otherwise "pass". Without `--unity` the verdict cannot be "pass".
A tool that exposes no token count leaves `tokens` empty; do not estimate it.

## Limits

- The regex checks are heuristics. A pass says the work has the required shape; a human still reads the diff.
- Tests named in a task are written by the tool under test, so `--unity` also reports a filter that matched nothing (`not found`).
- The results depend on the model and its settings. Compare runs only under the same ones.
- `prepare` commits the fixture inside the throwaway worktree. That commit is local and is never pushed.
