---
name: release-check
description: Prepare or review a release candidate; check compilation, EditMode results, generated files, startup, save and load, build configuration, debug restrictions and the build artifact. Use when the user asks for a release check, a build for players, or a review of what gates a release. It never publishes a release, tags, uploads, or changes remote settings.
---

# Release check

Canonical sources: `docs/SECURITY.md` (release-build and debug restrictions), `AGENTS.md` (Verification), `docs/BENCHMARKS.md` (optional performance comparison). This skill only orders the checks.

Scope: check and report. Do not create tags or releases, do not push to other branches, do not change repository, CI or store settings.

## Static checks (run anywhere)

```bash
python3 tools/verify.py release
```

It runs `docmap check --strict`, `rulesframe check`, `.meta` consistency and the SoA registry check. It checks each debug entry point for one of the build gates listed in `tools/verify.py`.
It also checks the editor version in the docs, enabled build scenes, the IL2CPP setting per platform and the license check in CI.
A `FAIL` line is a finding to report; `NOT RUN` lines are the checks it cannot do.
If `docs/SECURITY.md` and a project setting disagree (a Mono backend on a platform), report both and leave the choice to the repository owner.

## Checks that need Unity (report each as run or not run)

1. Compilation in the editor version of `ProjectSettings/ProjectVersion.txt`, no errors, new warnings listed.
2. EditMode suite: the result file of a local run, or the `unity-tests.yml` run. That job is skipped without the `UNITY_LICENSE` secret and a green run then proves nothing: read the job list, not the badge.
3. Startup: menu scene, then a world, console without exceptions.
4. Save, quit, load: the world and the player state come back; saves from the previous version still open.
5. Build configuration: IL2CPP, release (not development) build, no debug dashboard, terminal or debug command reachable (`docs/SECURITY.md`; `isDebugBuild` is true in development builds).
6. Artifact: it starts, the size is in the expected range of the previous build, no editor-only or test assemblies, no `.meta` or benchmark output inside.
7. Optional: a headless run and `tools/bench_compare.py` against a baseline from the same hardware. Timing is evidence, not a gate.

## Report

List every check as `passed (evidence)`, `failed (output)` or `not run (reason)`. Never write that a test or a build passed without its output in hand.
