# Post-v0.1 design directions

Layer: design directions for milestones after v0.1. Nothing here is part of v0.1, scheduled or implemented; no runtime code follows from this file.
The binding layer is [PHILOSOPHY.md](../../PHILOSOPHY.md) (sections 8 and 9); this file only projects it onto systems and does not change it.
A direction becomes a task only after it is specified under `AGENTS.md` (philosophy check, `docs/OPTIMIZATION.md` for hot paths, parameters as data in `SimulationRules`).

The repository has no specification of spatial ternary logic, memory crystals or fungal conductors; direction 1 is a constraint on the future specification, not a description of an existing system.

## 1. Entropy and drift of spatial logic

Constraint: a structure built from memory crystals and fungal conductors (balanced ternary logic) must not freeze the ecosystem into a static, perpetual circuit.

- Upkeep: holding a state costs energy and matter, booked in the same ledger as the costs of creatures (`EnergyLedger`). No configuration has zero net upkeep.
- Irreversible drift: stored states drift with time and use; the rate of fatigue and mutation is a rule. A structure left without maintenance loses its function in finite time.
- Living medium: a conductor is fungal, so it grows, dies and depends on soil and humus (`docs/map/soil.md`); a circuit on dead ground fails. This matches the Burnout of `docs/LORE.md` (section 2.3).
- No special path: the rules are the same for a structure of the player and of any creature.
- Cost: drift is applied by a periodic batch sweep, not per tick per cell, and allocates nothing on the tick path.
- Acceptance (headless run): an unmaintained circuit decays; a maintained one shows a measurable upkeep flow in the log; no run keeps a circuit constant at zero input.

## 2. The game with Death (10×10) as architectural mortality

Source: `docs/LORE.md`, section 4. The game with the Reaper is not a loss screen and not a puzzle with a correct answer. It is the mechanism that transfers unpredictability from one cycle of the world to the next.

- The final meaning of the game: a conscious, irreversible sacrifice of part of the accumulated structure to start the next, more complex cycle of the world.
- Irreversibility: a lost piece is struck from the Chronicle of precedents and has to be earned again (`docs/LORE.md`, section 4.3); there is no reload, undo or compensation by the world.
- Unpredictability: the Reaper plays the style of the debtor, so the result is not determined by preparation alone; this is the entry point of the unpredictable into the cycle.
- No victory state: mate to the Reaper is a legendary precedent, not an exit from mortality.
- Carry-over: what passes into the next cycle is the part of the structure that was not sacrificed; the next cycle is harder by a rule-defined amount (section 7 of the philosophy: never too easy).
- Equality: the cost is paid by the debtor alone and by the same rules for every body that is allowed to sit at the board.

## 3. The achievement graph as a map of anomalies

Terms: the achievement record of the game is the Chronicle of precedents (`docs/LORE.md`, section 4.2). The skill graph (`docs/design/skill_graph.md`) is a separate system of abilities and is not meant here.

Principle: progression records the detection of non-equilibrium states, rare ecological cycles and emergent failures, not the optimal run.

- A node is a predicate over the measured state of the world (the kind of quantities the simulation log already holds), not a completed task. The predicate is data.
- Rarity: a repeated anomaly is worth less than the first (the same decay as the novelty reward of the colony brain), so a safe optimal loop earns nothing after its first detection.
- No grinding: a node cannot be bought or ground out; it is detected from the state, by the same rules for everyone (philosophy, section 7).
- Participation: as in the existing rule, a precedent reached with the colony is counted for every creature that took part.
- Existing precedents that already fit the principle (for example the rescue of a dying nest) are kept; precedents that reward flawless execution only are to be re-read against it when the graph is specified.
