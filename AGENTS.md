# TheRavine — rules for AI contributors

Unity 6.7 (`6000.7.0f1`), C#. Own code: `Assets/Scripts`. Tests: `Assets/Tests/EditMode`. Task prompts follow [docs/PROMPT_TEMPLATE.md](docs/PROMPT_TEMPLATE.md).
Task prompts and instructions are in English. The final explanation to the user is in Russian, without introductions or closing phrases.

## What to read
Read only what the task touches. The Philosophy and Project constraints sections below are sufficient for everything else.

| The change touches | Read first |
|---|---|
| Agent AI, colonies, learning, speech, stress, skills; experiments, logs; laws over rule axes (codex); lineage, knowledge | [ai](docs/map/ai.md) lists its sub-maps; laws: [codex](docs/map/codex.md) |
| Money, exchange, colony trade, trading posts, lobbying, slot machine; shadow colonies | [economy](docs/map/economy.md), [shadow-market](docs/map/shadow-market.md) |
| Virology; biosphere; critters; buildings | [virology](docs/map/virology.md), [biosphere](docs/map/biosphere.md), [critters](docs/map/critters.md), [buildings](docs/map/buildings.md) |
| World, chunks, NAL, ticks, camera, render; ravine; landforms; soil, humus | [world](docs/map/world.md), [ravine](docs/map/ravine.md), [landforms](docs/map/landforms.md), [soil](docs/map/soil.md) |
| Sun, shadows, ambient light, sun shafts; water reflections | [lighting](docs/map/lighting.md), [water](docs/map/water.md) |
| Map events: fire, wild winds; weather, wind, fog, tornadoes | [map-events](docs/map/map-events.md), [weather](docs/map/weather.md) |
| Player, Netcode; blows; mining; eating, chronicle | [player-net](docs/map/player-net.md), [combat](docs/map/combat.md), [mining](docs/map/mining.md); [needs](docs/map/player-needs.md) |
| Agent navigation and memory | [spatial](docs/map/spatial.md) |
| Agent motion, birds, other jobs | [docs/map/jobs.md](docs/map/jobs.md) |
| Entity base classes, mobs, small modules; craft, materials, quality of things | [entities](docs/map/entities.md); [craft](docs/map/craft.md) |
| Lifecycle, services, saves, settings, timers, input; sound | [docs/map/core.md](docs/map/core.md); [sound](docs/map/sound.md) |
| Inventory, UI, guide | [inventory](docs/map/inventory-ui.md), [body](docs/map/body-ui.md), [colony](docs/map/colony-ui.md), [guide](docs/map/guide.md), [UI_STYLE](docs/UI_STYLE.md) |
| Terminal, Rive, gestures; which windows and indicators show | [terminal](docs/map/terminal.md); [view](docs/map/view-ui.md) |
| A hot path ([list](docs/map/HOT_PATHS.md)); per-agent SoA; benchmarks | [OPTIMIZATION](docs/OPTIMIZATION.md); [storage](docs/map/agent-storage.md); [benchmarks](docs/map/benchmarks.md) |
| RPCs, loaders, the Rive interpreter, external input | [docs/SECURITY.md](docs/SECURITY.md) |
| A new mechanic or rule | [PHILOSOPHY.md](PHILOSOPHY.md); for life, energy, genes, death: [docs/BIOSPHERE.md](docs/BIOSPHERE.md) |
## Search
- Search `Assets/Scripts` and `Assets/Tests` only. Third-party code: `Assets/Plugins`, `Assets/Packages`; do not read it.
- Do not read `*.meta` (except the GUID of a script you remove), `Assets/Scripts/Core/NewInputSystem/GameInput.cs` (generated), `Assets/Scripts/ObjectSystem/Map/Tools/FastNoiseLite.cs` (vendored).
- `docs/map/INDEX.md` gives each type's file, line and assembly references; `docs/map/LARGE_FILES.md` outlines the members of files over 500 lines.

## Documentation
- A change that moves, renames, adds or deletes a file or type named in `docs/map` updates that map in the same commit.
- After changing `.cs` files run `python3 tools/docmap.py gen`, then `python3 tools/docmap.py check`; commit the regenerated files. Map rules: [docs/map/README.md](docs/map/README.md).
- Checklists for recurring work are in `.claude/skills/` (`add-agent-soa`, `performance-audit`, `release-check`); any tool can read them as plain text. Shared checks: `python3 tools/verify.py`.
- Never commit ideas, backlogs, proposals, known defects, open problems or vulnerabilities (no idea files, TODO lists, DEFERRED sections, audit findings). Keep them in the chat report or outside git.

## Asset layout
- Group assets by type, then by feature. Keep prefabs in Assets/Prefabs, materials in Assets/Material, meshes in Assets/Meshes, shaders in Assets/Shaders and sprites and UI atlases in Assets/Sprites.
- Keep textures in Assets/Sprites/Textures, audio in Assets/Audio, animations in Assets/Animations and scenes in Assets/Scenes. Generators follow the same layout. Move each asset with its metadata.

## Philosophy
- The player is one of the creatures: a rule that works for the player works for all creatures, and vice versa. No hidden advantages or special paths for the player.
- Equality is before the laws, not of outcome: innate differences and earned advantages are kept; never level, redistribute or cap a creature's achievements to equalise them.
- Rules are data that can be changed: parameters live in SimulationRules / ScriptableObject, not in code.
- Do not script what can emerge by itself: no scripted roles or scenarios if the behaviour can come from adaptation and learning.
- Liveliness and scale matter more than detail: nothing should limit the amount of life. Levers for the player's experience: PHILOSOPHY.md section 6.
- Appearance does not change the essence of the world.
- Growing together: the world improves with the player as well as with the creatures and the environment; it must never become too easy.

If a task item contradicts the philosophy, do not perform it: describe the conflict in DEFERRED and propose a variant that complies with it.

## Project constraints
- Priority: performance → correctness → extensibility.
- Determinism is not required: RavineRandom, parallel reductions with floating-point order, FloatMode.Fast are allowed; do not propagate seeds.
- Libraries: UniTask, R3 (reactive code only where it already exists; do not add new reactive code), RavineTween.
- Write code that reads like the surrounding code: match its comment density, naming and idioms. No `#region`.
- Zero allocation per tick on hot paths (`docs/map/HOT_PATHS.md`); their rules are in `docs/OPTIMIZATION.md`.
- New numeric constants of agent simulation — only in SimulationRules, never hard-coded. A field read on a hot path gets `[FrameField]`, then `python3 tools/rulesframe.py gen`.
- Player tuning and UI constants — [SerializeField] next to existing fields; name such an exception in the report.
- Simulation time is only SimulationClock; Time.time, Time.deltaTime and UniTask.Delay are not used in agent logic. Player input and physics may use Unity time where the file already does.
- Do not create a PR unless asked. Do not multiply commits — only when meaningful; do not write the model identifier in commit messages.
- Tests may be written and modified. Never delete, skip or weaken an existing test to make it pass; change one only with the behaviour it checks. State in the report whether tests were run.
- If a change touches network code: the server is the source of truth; validate client requests on the server.
- If a change removes code: grep the name across Assets and the GUID from .meta across .prefab/.unity/.asset files first. Delete a script together with its .meta. Do not hand-edit asset YAML.

## Task procedure
- Use the existing `claude/practical-mendel` branch for every commit and push. Switch to it before editing, even if the session starts on another branch. Never create other branches.
- Perform the items in order. Check each "Done when". Report missing files named by the task, do not guess their contents and continue with the other items.

## Verification
- Do not compile, run EditMode tests or wait for the `unity-tests.yml` CI run: the author checks compilation and tests in the Unity 6.7 editor.
- Run `python3 tools/verify.py docs`, report compilation and tests as not run, and claim no runtime effect.
- Before the push, re-read the whole diff once: allocations on hot paths, hard-coded simulation constants, special paths for the player. Do not claim "verified" for a check that was not performed.

## Response format
1. For each item: what was changed (files), what was verified, what was not verified.
2. Expected effect of each item — one line.
3. Push with `git push -u origin claude/practical-mendel`. On a network error, retry with waits of 2, 4, 8, 16 seconds.
4. DEFERRED, only when there is something to put there: decisions that require the author, conflicts with the philosophy, side problems found. One line per element.
