# Project maps

One map per subsystem. Open only the map of the area the task touches; the routing table is in `AGENTS.md`.

| File | Covers |
|---|---|
| `docs/map/core.md` | Entry point, scene lifecycle, services, saves, settings, timers, input, day cycle |
| `docs/map/sound.md` | Voices, world sound intake, ambience, bird and weather sounds, clips |
| `docs/map/graphics.md` | Client quality profiles, URP, AO, GI, probes, SSR, display settings |
| `docs/map/water.md` | Water surface: reflections, refraction, ripples of the wind, rain rings |
| `docs/map/lighting.md` | Sun shadows, sky ambient, sun shafts and lens flares, normal maps |
| `docs/map/entities.md` | `AEntity`, components, player / mob entities, mob streaming, small gameplay modules |
| `docs/map/player-net.md` | Player controller, Netcode, server authority, camera input |
| `docs/map/view-ui.md` | Which windows and indicators show, their size, strength and place; recovery of blows |
| `docs/map/combat.md` | Strikes and stances of agents and players, their signals and numbers |
| `docs/map/mining.md` | Rock that needs a tool, the time of mining, slabs, thread |
| `docs/map/player-needs.md` | Eating at hand, rock for the nest, chronicle of the player's line |
| `docs/map/ai.md` | Agents, shared brain, perception, speech, per-agent systems |
| `docs/map/ai-colony.md` | Population checkpoints, colonies, reseed, fission, nest and caste state |
| `docs/map/ai-skills-stress.md` | Skill graph, stress, social relief, help log |
| `docs/map/ai-experiments.md` | Experiment arms, ablations, control scenario, logs, headless runs |
| `docs/map/agent-storage.md` | Per-agent rows: storage registry, `NativeColumn`, swap-back removal, `ManagerIndex` invariant |
| `docs/map/benchmarks.md` | Frame bottleneck classifier, performance window, render scale comparison, benchmark suite and comparison tools |
| `docs/map/codex.md` | Laws over rule axes: price-bounded admissibility, support, aggregation, colony legislator |
| `docs/map/economy.md` | Accounts, conservation and decay, order book, stock census, market maker, what is saved |
| `docs/map/shadow-market.md` | Shadow colonies of the exchange: money, goods, limits, mood of prices |
| `docs/map/virology.md` | Genome tape, ribosome, strains, infection |
| `docs/map/biosphere.md` | Chemistry of four elements, cellular organisms with a regulatory genome |
| `docs/map/lineage-knowledge.md` | Two-parent lineage, compatibility loci, per-agent knowledge expressions |
| `docs/map/buildings.md` | Building genes, run-time plans, build sites, upkeep, walls as shelter, player build RPC |
| `docs/map/world.md` | Chunks, terrain, objects, collision, random ticks, NAL |
| `docs/map/world-camera.md` | Camera rings and rendering |
| `docs/map/construction-rendering.md` | Construction palette, world-space coverage, near chunk meshes |
| `docs/map/structures.md` | Structures generated with the chunk: presets, greedy collapse, stamping |
| `docs/map/soil.md` | Soil compaction from foot traffic, sub-chunk humus grid, chunk format 8, grass shader feed |
| `docs/map/ravine.md` | Ravine: valley, mountain range, plateau generator, relative water, backdrop, explored land |
| `docs/map/landforms.md` | Landform layer: local terrain, river and erosion rules from blended presets |
| `docs/map/map-events.md` | `GlobalMapEvents` over `MapGenerator`: fire, wild winds |
| `docs/map/weather.md` | Storm cells, the shared wind of the chunks, tornadoes, humidity and fog, lightning, clouds |
| `docs/map/jobs.md` | Agent motion, move planner, bird boids, menu boids |
| `docs/map/inventory-ui.md` | Inventory, craft, item data, UI |
| `docs/map/craft.md` | Craft by likeness of properties, material vectors, recipes, quality of things |
| `docs/map/body-ui.md` | Body readings panel, control hints, ambient cue, body stack, age milestones |
| `docs/map/colony-ui.md` | Colony needs reading, its RPC, panel and world marks, build and mark feedback |
| `docs/map/guide.md` | The player guide: one lesson at a time from the state of the body and the colony |
| `docs/map/terminal.md` | Terminal, Rive interpreter, gestures |
| `docs/map/HOT_PATHS.md` | Files and methods under the zero-allocation rule, tick order |
| `docs/map/INDEX.md` | Generated: folders, assemblies, top-level types with different file names |
| `docs/map/LARGE_FILES.md` | Generated: member outline with line numbers for files over 500 lines |

## Tools

- `python3 tools/docmap.py gen` rewrites `INDEX.md` and `LARGE_FILES.md`.
- `python3 tools/docmap.py check` fails on a path that does not exist, on a backticked name that does not occur in the code and on a map over budget (rule 1).
- `python3 tools/docmap.py check --strict` also fails when the generated files are stale.
- `python3 tools/rulesframe.py gen` rewrites `SimulationRules.Frame.g.cs` (`RulesFrame`) from the `[FrameField]` fields;
  `check` fails on a stale file, a field without a member or a member without a source.
- CI runs both checks on every push: `.github/workflows/docs.yml`.
- `python3 tools/verify.py` bundles the checks that need no Unity (`docs`, `meta`, `soa`, `scope`, `hot`, `release`); the skills in `.claude/skills/` call it.
- `docs/AI_EVAL.md` describes the optional evaluation of contributor instructions (`tools/eval/run_eval.py`).

## Reading a task

- `python3 tools/docmap.py measure AGENTS.md docs/map/ai.md` sums selected files once. Default: root instructions. Estimates use four bytes per token. Soft targets do not block CI.
- `python3 tools/docmap.py sections docs/OPTIMIZATION.md` lists inclusive ranges. Read the introduction, AI procedure, applicable rules and linked sections. Recompute ranges after edits.
- Hot code: sections 1–2, 5 and 10, plus 6 for SoA and 7 for jobs. For RPCs use `docs/SECURITY.md` sections 1–6, 12–15 and applicable transport and input rules.
- For saved logs use `python3 tools/unity_summary.py LOG`. It groups diagnostic lines, strips UTC timestamps and shows the first ten unique matches with source lines. Check full logs when needed.
- `python3 tools/unity_summary.py --editmode REPORT` checks saved NUnit XML. CI keeps the full artifact and lists up to ten failed cases even when the runner fails.

## Rules for these files

1. Size budget, checked by `docmap.py`: `AGENTS.md` 80 lines, a map 150 lines, a nested `AGENTS.md` 30 lines, any line 200 characters. Over budget means split, not grow.
2. One fact per line, under 200 characters. A search hit must be usable alone.
3. Every path starts at the repository root.
4. A map describes the present. History belongs to `git log`.
5. Whatever a script can derive is generated: counts, line numbers, type locations, assembly references.
6. Hand-written content is what code cannot say: entry points, data flow, invariants, reasons.
7. One source of truth per fact; other files link to it.
8. A new subsystem gets a map file and a row in the routing table of `AGENTS.md` in the same commit.
9. A change that moves, renames, adds or deletes a file named in a map updates that map in the same commit.

## Map template

```markdown
# <Subsystem>
Root: `Assets/Scripts/...`. Assembly: `...`. Tests: `Assets/Tests/EditMode/...`.

## Entry points
| Type | File | Role |

## Data flow
Numbered steps.

## Invariants
What breaks silently if violated.

## Hot paths
Link to the section of HOT_PATHS.md, or "none".
```

## Structural rules for new code

Applied when a file is created or touched for another reason; no mass refactor.

1. One top-level type per file, file named after the type. A small helper struct next to its only user is the exception.
2. Namespace mirrors the folder: `TheRavine.<TopFolder>.<SubFolder>`. Existing namespaces are not renamed in bulk.
3. Soft limit of 500 lines per own file. Over it, split by responsibility into partial files named `<Type>.<Role>.cs`.
4. In hot systems split by tick phase, so the file name says whether the code is hot (`EntityModel.Cycle.cs`).
5. A new top-level folder under `Assets/Scripts` gets its own asmdef.
6. A renamed or moved file is moved with `git mv` together with its `.meta`.
7. A new interface needs a second implementation or a test double; otherwise use the concrete type.
