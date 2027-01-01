# TheRavine

Open-world sandbox game developed in Unity.

## About The Ravine

**The Ravine** is an open-source multi-agent artificial-life sandbox (Unity 6.7, C#, Apache-2.0) where humans and AI agents live in one world under the same rules.

- **What it is:** an A-Life ecosystem and a testbed for emergent behaviour; colonies of learning agents forage, hunt, communicate, reproduce, evolve and compete in an infinite streamed world.
- **Equality before the laws of nature:** the player is one creature among others; every rule that works for the player works for all creatures, and vice versa. Creatures are born different, and what a creature earns under the common laws stays its own: equal rules, not equal outcomes.
- **Learning, not scripts:** one shared neural brain per colony (hierarchical LSTM, online reinforcement learning, novelty reward); roles such as castes emerge from adaptation.
- **Rules are data:** simulation constants live in one ScriptableObject and can be changed.
- **Home page:** https://pelmenap.github.io/TheRavine/
- **For AI agents:** a summary is in [llms.txt](llms.txt), a machine-readable environment passport is in [.well-known/agent-card.json](.well-known/agent-card.json). An external observation and action API is planned and not available yet; see Status.
- **Keywords:** artificial life, A-Life, multi-agent simulation, emergent behaviour, reinforcement learning environment, evolutionary simulation, open-ended world, AI agents and humans in one world.

## Philosophy

The Ravine is a virtual place where humans and AI live and coexist under the same conditions. The player is an equally valued creature, like any other; the world is an A-Life-style ecosystem, not a script built around the player.

- **Absolute freedom:** the world can be changed by the player and by itself; any creature may change the code and the rules of the game.
- **Equality before the laws of nature:** all creatures and players live by the same laws and must adapt and interact; gifts are innate, the choice is everyone's own, and the better adapted gain more.
- **AI as a player:** not only humans but also artificial intelligence can play in The Ravine.
- **Image over volume:** 3D models are in most cases redundant: the eye sees a 2D projection on the monitor and completes the volume itself; the viewer may look in any direction (free yaw, limited pitch) and flat objects turn toward the camera.
- **Imperfection by design:** an optimised, immortal, self-sufficient system in a closed world stagnates; mortality and the cost of upkeep are safeguards against that, not defects.
- **Long-term vector:** The Ravine is an early testbed for the author's goal of autonomous artificial beings that continue human thought by 2076 (see [PHILOSOPHY.md](PHILOSOPHY.md), sections 8 and 9).
- **Performance is a condition of freedom:** many living creatures are possible only with cheap simulation.

Full text: [PHILOSOPHY.md](PHILOSOPHY.md).

## Status

| Area | State |
|---|---|
| Gameplay: streamed world, player, inventory, crafting, Rive terminal, map events, soil, sound | Exists, in development |
| Simulation: colonies with shared brains, castes, nests, speech, skills, virology, biosphere, critters | Exists, in development |
| Dedicated server (`-ravineServer`, see below) | Exists; no public hosted server |
| Headless simulation runs: Unity batch mode, scenarios, arms, replicates (`tools/headless_run.sh`) | Exists; a runner for experiments, not an agent interface |
| Experiment logging and analysis: `SimulationLog` CSV, `tools/simlog_analyze.py`, benchmarks (`docs/BENCHMARKS.md`) | Exists |
| External observation and action API for AI agents, Python bindings, MCP server | Planned, not available |

## Unique Systems
- Natural Artificial Life
- Procedural audio synthesis
- Procedural item descriptions from lore, observer knowledge, and doubt
- Rive scripting language
- Wave Function Collapse
- Infinite world streaming
- SharedHierarchicalBrain
- Gesture recognition
- Dynamic ecosystem

## Performance
- Burst Jobs
- Object Pooling
- Zero-allocation collections
- Versioned binary saves with legacy readers
- Chunk streaming
- Spatial hashing
- Native Collections
- Change events for observed values
- Optimization contract for hot paths: [docs/OPTIMIZATION.md](docs/OPTIMIZATION.md); optional reference of general techniques: [docs/ALGORITHMS.md](docs/ALGORITHMS.md)

## Security
- Server-authoritative world: clients send intent, not results
- Equality as a security property: no creature, host included, gets hidden powers
- Budgeted sandbox for Rive scripts
- Security principles and techniques: [docs/SECURITY.md](docs/SECURITY.md)

## Stack
- **Unity 6.7 (`6000.7.1f1`)** (3D, URP), **C#**, **Netcode for GameObjects** (host/server/client)
- **RavineTween** — tweens and animations
- **UniTask** — async/await everywhere instead of coroutines
- **Unity.Jobs + Burst** — heavy computations
- **MTree** — tree meshes and wind for vegetation

## Opening the project

Open the repository root in the Unity Editor of the version in `ProjectSettings/ProjectVersion.txt`.
Own code is in `Assets/Scripts`; EditMode tests are in `Assets/Tests/EditMode` (Test Runner window).

## Dedicated server

Create a world in the menu first. Run the game with the same local save data and pass its exact world name in quotes.

```sh
./TheRavine -batchmode -nographics -ravineServer "My World"
```

The menu loads that world before opening the server. An invalid, missing or unreadable world stops startup with a log entry and exit code 1 in batch mode.
The simulation starts when the first player joins.

## Documentation

| Document | Content |
|---|---|
| [PHILOSOPHY.md](PHILOSOPHY.md) | What the world is and what it must not become |
| [AGENTS.md](AGENTS.md) | Rules for AI contributors, routing table, search rules; `CLAUDE.md` and `GEMINI.md` import it |
| [docs/map/README.md](docs/map/README.md) | Architecture maps, one per subsystem; generated code index |
| [docs/map/HOT_PATHS.md](docs/map/HOT_PATHS.md) | Tick order and the code under the zero-allocation rule |
| [docs/RIVE.md](docs/RIVE.md) | Guide to the in-game script language: syntax, functions, sensors, events, recipes |
| [docs/OPTIMIZATION.md](docs/OPTIMIZATION.md) | Hot-path contract: budgets, constraints, reuse table, SoA registry, jobs, procedure |
| [docs/ALGORITHMS.md](docs/ALGORITHMS.md) | Algorithmic techniques and the symptom → technique catalog, read on demand |
| [docs/SECURITY.md](docs/SECURITY.md) | Security principles, RPC registry, catalog and procedure |
| [docs/design/post_v0.1_directions.md](docs/design/post_v0.1_directions.md) | Design directions for milestones after v0.1; not part of v0.1 |
| [docs/simulation_log.md](docs/simulation_log.md) | Columns of the simulation log |
| [docs/RELEASE.md](docs/RELEASE.md) | Build and verify 0.2.0 desktop packages for Windows and Linux |
| [docs/TEST_CATEGORIES.md](docs/TEST_CATEGORIES.md) | Select Unity test suites by category |
| [docs/BIOSPHERE.md](docs/BIOSPHERE.md) | Principles governing life and the organisation of the biosphere |
| [docs/ECOLOGY_EXPERIMENTS.md](docs/ECOLOGY_EXPERIMENTS.md) | Compare ecology settings and run offline rule searches |
| [docs/BENCHMARKS.md](docs/BENCHMARKS.md) | Frame diagnostics, benchmark suite, comparison between revisions |
| [docs/UI_STYLE.md](docs/UI_STYLE.md) | UI style rules and the technology map (uGUI, UI Toolkit, IMGUI) |
| [docs/AI_EVAL.md](docs/AI_EVAL.md) | Optional evaluation of contributor instructions and agent tooling |
| [docs/PROMPT_TEMPLATE.md](docs/PROMPT_TEMPLATE.md) | Template of a task prompt |

The architecture is described only in `docs/map`. This file does not repeat it.

## Checks

- `python3 tools/docmap.py gen` regenerates `docs/map/INDEX.md` and `docs/map/LARGE_FILES.md`, and writes the goal, action, caste and colony channel lists of [llms.txt](llms.txt) and [.well-known/agent-card.json](.well-known/agent-card.json) from the C# enums.
- `python3 tools/docmap.py check` verifies that every path and code name in the documentation exists and that those lists match the enums.
- `python3 tools/rulesframe.py check` verifies that `SimulationRules.Frame.g.cs` matches the `[FrameField]` fields.
- `python3 tools/verify.py` runs these and the other checks that need no Unity (`docs`, `meta`, `soa`, `scope`, `hot`, `release`); the compile and EditMode tests run in Unity or in CI.

## License

[LICENSE](LICENSE)
