# TheRavine — rules for AI contributors

Unity 6.7 (`6000.7.1f1`), C#. Own code: `Assets/Scripts`. Tests: `Assets/Tests/EditMode`. Task prompts follow `docs/PROMPT_TEMPLATE.md`.
English prompts and instructions. Reply in Russian without introductions or closing phrases.
For experiments follow `docs/EXPERIMENTS.md`. Use `tools/headless_run.sh` offline. Keep runs/ local. Never add a menu, host or player to start a background run.
## What to read
Read relevant maps and local rules. Use `python3 tools/docmap.py sections docs/SECURITY.md` for line ranges. Always read applicable invariants and AI procedures. Expand when unsure.

| The change touches | Read first |
|---|---|
| Agent AI, colonies, learning, speech, stress, skills; experiments, logs; laws over rule axes (codex); lineage, knowledge | `docs/map/ai.md` lists its sub-maps; laws: `docs/map/codex.md` |
| Money, exchange, colony trade, trading posts, lobbying, slot machine; shadow colonies | `docs/map/economy.md`, `docs/map/shadow-market.md` |
| Virology; biosphere; critters; buildings | `docs/map/virology.md`, `docs/map/biosphere.md`, `docs/map/critters.md`, `docs/map/buildings.md` |
| World, chunks, NAL, ticks; ravine; landforms; soil, humus | `docs/map/world.md`, `docs/map/ravine.md`, `docs/map/landforms.md`, `docs/map/soil.md` |
| Camera, rendering, aiming, structures, construction | `docs/map/world-camera.md`, `docs/map/graphics.md`, `docs/map/aim.md`, `docs/map/structures.md`, `docs/map/construction-rendering.md` |
| Sun, shadows, ambient light, sun shafts; water reflections | `docs/map/lighting.md`, `docs/map/water.md` |
| Map events: fire, wild winds; weather, wind, fog, tornadoes | `docs/map/map-events.md`, `docs/map/weather.md` |
| Player, Netcode; blows; mining; eating, chronicle | `docs/map/player-net.md`, `docs/map/combat.md`, `docs/map/mining.md`; `docs/map/player-needs.md` |
| Agent navigation and memory | `docs/map/spatial.md` |
| Agent motion, birds, other jobs | `docs/map/jobs.md` |
| Entity base classes, mobs, small modules; craft, materials, quality of things | `docs/map/entities.md`; `docs/map/craft.md` |
| Lifecycle, services, saves, settings, timers, input; sound | `docs/map/core.md`; `docs/map/sound.md` |
| Inventory, UI, guide | `docs/map/inventory-ui.md`, `docs/map/body-ui.md`, `docs/map/colony-ui.md`, `docs/map/guide.md`, `docs/UI_STYLE.md` |
| Terminal, Rive, gestures; which windows and indicators show | `docs/map/terminal.md`; `docs/map/view-ui.md` |
| A hot path (`docs/map/HOT_PATHS.md`); per-agent SoA; benchmarks | `docs/OPTIMIZATION.md`; `docs/map/agent-storage.md`; `docs/map/benchmarks.md` |
| RPCs, loaders, the Rive interpreter, external input | `docs/SECURITY.md` |
| A new mechanic or rule | `PHILOSOPHY.md`; for life, energy, genes, death: `docs/BIOSPHERE.md` |
## Search
- Search game code only in `Assets/Scripts` and `Assets/Tests` except removal checks. Third-party code: `Assets/Plugins`, `Assets/Packages`; do not read it.
- Do not read `*.meta` (except the GUID of a script you remove), `Assets/Scripts/Core/NewInputSystem/GameInput.cs` (generated), `Assets/Scripts/ObjectSystem/Map/Tools/FastNoiseLite.cs` (vendored).
- Find the symbol first. Try Type.cs and Type.*.cs, then search `docs/map/INDEX.md` for differently named top-level types. Use `docs/map/LARGE_FILES.md` for member ranges before reading large files.
- Reuse current context. For Unity or CI logs start with `python3 tools/unity_summary.py LOG`. Check original lines for missing details and verify exit status separately.
## Documentation
- Update affected maps in the same commit for file or type additions, moves, renames and deletions.
- After changing `.cs` files run `python3 tools/docmap.py gen`, then `python3 tools/docmap.py check`; commit the regenerated files. Map rules: `docs/map/README.md`.
- Checklists in `.claude/skills/`: `add-agent-soa`, `performance-audit`, `release-check`. Shared checks: `python3 tools/verify.py`.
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
- Priority: performance → correctness → extensibility. Trace data from inputs to consumers. Choose the smallest change that satisfies the contract and preserves invariants.
- Check existing rules, data and code, then C#, Unity and installed libraries before adding logic. Avoid speculative abstractions and unrelated refactoring.
- Determinism is not required: RavineRandom, parallel reductions with floating-point order, FloatMode.Fast are allowed; do not propagate seeds.
- Libraries: UniTask, RavineTween.
- Match local comment density, naming and idioms. No `#region`.
- Zero allocation per tick on hot paths (`docs/map/HOT_PATHS.md`); their rules are in `docs/OPTIMIZATION.md`.
- New numeric constants of agent simulation — only in SimulationRules, never hard-coded. A field read on a hot path gets `[FrameField]`, then `python3 tools/rulesframe.py gen`.
- Player tuning and UI constants — [SerializeField] next to existing fields; name such an exception in the report.
- Simulation time is only SimulationClock; Time.time, Time.deltaTime and UniTask.Delay are not used in agent logic. Player input and physics may use Unity time where the file already does.
- PRs only on request. Only meaningful commits, no model IDs in messages.
- Add or update a focused regression test for nontrivial logic changes. Never delete, skip or weaken an existing test to make it pass; change one only with the behaviour it checks.
- If a change touches network code: the server is the source of truth; validate client requests on the server.
- On removal: git grep name in Assets and `.meta` GUID in `.prefab`/`.unity`/`.asset`; delete script with `.meta`. Edit asset YAML only when explicitly implied.

## Task procedure
- Switch to existing `claude/practical-mendel` before editing. Commit and push only there. Never create other branches.
- Work in order. Check each "Done when". Report missing files without guessing their contents and continue.
## Verification
- Do not compile, run EditMode tests or wait for the `unity-tests.yml` CI run: the author checks compilation and tests in the Unity 6.7 editor.
- Run `python3 tools/verify.py docs`, report compilation and tests as not run, and claim no runtime effect.
- Before the push, re-read the whole diff once: allocations on hot paths, hard-coded simulation constants, special paths for the player. Do not claim "verified" for a check that was not performed.

## Response format
1. Lead with results. Per item, give files, expected effect, checks run and skipped. Keep exact errors and risks. Omit recaps.
2. Push with `git push -u origin claude/practical-mendel`. On a network error, retry with waits of 2, 4, 8, 16 seconds.
3. DEFERRED only if needed. One line per author decision, philosophy conflict or side issue.
