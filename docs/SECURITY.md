# TheRavine Security Guide

Freedom without protection is the freedom of the strongest. Security in the Ravine does not guard the developer's control over the world: it guards equality. No creature, human or AI, local or remote, may gain a hidden advantage, take what belongs to the shared world, or stop the world from living.

This file is a set of principles and techniques. When working on code, the AI checks it in order: first the principles (sections 1–13), then the project registers (sections 14–17), then the "threat → defense" catalog, then the procedure at the end. A gap found while working is fixed or reported in the chat report; it is never recorded in the repository.

---

## 1. Threat Model Before Code

Before writing code that accepts anything from outside, name who sends it and what they gain by lying.

- **Remote client**: untrusted. Can send any bytes, any argument values, at any rate, in any order, and pretend to be anyone it can name.
- **Host player**: a player like any other. Running the server grants no privileges in the world (PHILOSOPHY §2).
- **Local player on their own machine**: owns their machine and their single-player saves. Tampering with one's own offline world is not an attack; tampering that reaches other players is.
- **Scripts (Rive) and future mods**: creatures changing the rules. Treated as untrusted code with a budget.
- **Files from strangers**: shared worlds, chunks, neural models, gesture libraries. A file is a message from an unknown sender.
- **Generated text**: item descriptions, speech, names, `~print`. Text may contain markup and instructions.
- **Third-party code**: vendored packages and native libraries (`Assets/Packages`, `Assets/Plugins`). Runs with full trust, so it is trusted only at a known version (section 16).

A trust boundary is wherever one of these enters the simulation: RPC handler, file reader, script interpreter, text renderer.

## 2. The Server Is the World

There is one world and the server keeps it. A client sends intent, never results.

- ServerRpc arguments are intentions: direction, target cell, token sequence, object id from the inventory. Never values: currency, force, speed, position, health, damage.
- The server computes the consequence with its own rules and its own state, then replicates it.
- Identity comes from the transport: `RpcParams.Receive.SenderClientId` / `OwnerClientId`, never from an argument.
- `[ServerRpc]` keeps `RequireOwnership = true`. `RpcInvokePermission.Everyone` only for requests that do not touch per-object state.
- `NetworkVariable` write permission is `Server`. A `NetworkVariable` written from a client-supplied absolute value is a client-authoritative variable in disguise.
- `NetworkTransform` stays server-authoritative. Client-side prediction is a view, not a fact.
- Client-side cooldowns and delays are UX only. Every limit that matters is enforced again on the server.
- Replication is complete: the consequence of an accepted request reaches every client that observes that part of the world, not only the requester. A reply to the owner is an acknowledgement, not replication.
- A client that joins later receives the current state of what it observes (edits, spawned objects, vitals), not the state the world had at generation.
- A request that only resets state (stop, cancel, release) is still a request: its effect goes through the same server integration as the action it cancels and cannot skip a rate the server enforces (deceleration, cooldown).

## 3. Equality Is a Security Property

The philosophy allows any creature to change the rules. It forbids a creature changing them only for itself.

Equality here means equal rules, not equal outcomes: an advantage earned through the same path with the same costs is legitimate and stays with its owner. What is forbidden is an advantage that comes from who the creature is (host, player, local process) rather than from what it did.

- A power either exists for everyone through the same server path with the same costs (energy, cooldown, reach), or it is a developer tool gated by `Debug.isDebugBuild` and refused while a session has remote clients.
- The host's local input goes through the same validation as a remote RPC. "It is the host" is never a reason to skip a check.
- AI agents and humans use the same action API and the same validation. `SpeakServerRpc` is the reference: alive check, length, bit range, cooldown, energy cost, then emit.
- Rule changes are data (PHILOSOPHY §7.3): validated like any other input, applied by the server, visible to all.
- A place where the code knowingly departs from this section is listed in section 15 with its reason. An exemption that is not listed there is a defect.

## 4. Validate at the Boundary, Then Trust

Validation happens once, at the trust boundary. Inside the simulation, data is trusted and hot paths stay clean (OPTIMIZATION §2).

- Floats: `math.isfinite` on every component before any arithmetic. NaN propagates silently through physics and neural networks.
- Continuous intent is clamped: direction normalized, speed `math.saturate`d, force from a server-side curve.
- Discrete values are rejected, not repaired: enum in range, id present in the catalog, level within `ObjectInfo.MaxLevels`, length within the constant, bitmask fits its width.
- Spatial requests are checked against the server's own position of the actor (reach + tolerance + bounded latency compensation).
- Cheap checks first: range and sign in O(1) before any lookup. Argument checks and the cooldown come before component lookups, catalog lookups and service resolution.
- Validation is zero-alloc: no string formatting on the success path; RPC handlers are a server hot path.
- Do not re-validate inside the tick what the boundary already guaranteed.

## 5. Server Clock, Not Client Cadence

A client controls how often it calls. The server must not let frequency become power.

- Never integrate with an interval the client implies (`sendInterval` per call). Measure `dt` on the server since the actor's last accepted request and clamp it.
- Every request kind that changes the world has a per-client budget: cooldown timestamp (as `SpeechBus.TryStartCooldown`) or a token bucket.
- Rate limits are per actor, stored in the actor's SoA slot or component; checking is O(1) and allocation-free.
- Extra requests are dropped silently or counted; they are not logged one by one.
- Every RPC has a budget, including the cheap ones. A handler that is O(1) still costs deserialization and a call per message; "it only stores intent" is a reason for a generous budget, not for none.
- A value the client reports about its own past (how long a button was held, how long a craft took) is checked against server time between the two requests.

## 6. Budget Everything the Adversary Can Spend

Section 1 of OPTIMIZATION budgets the frame for creatures. The same budget must hold against a hostile creature.

- Every quantity an untrusted input controls has an upper bound known in advance: spawned objects per client, bytes per message, allocations per request, log lines per second, file size, script operations, recursion depth, total wait time.
- Spawning on request: at most one instance per owner (check before `Instantiate`).
- Amplification is checked: one cheap request must not cause expensive work (world rebuild, file I/O, broadcast to all clients) without a budget.
- Logs are a resource: refused requests increment counters; a rate-limited summary is written, not a line per event. File writes are not synchronous per message.
- Collections that grow from external events (logged errors, pending requests) are bounded rings, not lists.

## 7. Files Are Messages from Strangers

A save may be shared, edited, truncated, or crafted. Loading never crashes the world and never allocates what the file asks for without checking.

- Header first: magic, format version, expected seed / key, then data. Unknown version → refuse.
- Every length is checked against the remaining stream and against the expected shape before `new`: a layer size from the file is compared with the architecture constant, not used to allocate.
- Floats read from files pass `math.isfinite`; ids are checked against the catalog at load, not at first use.
- Writes are atomic: temp file + move (as `ChunkStore`). A crash mid-write leaves the previous version.
- `SaveArchive` and `BinaryReader` only for the project's own concrete types; no polymorphic or type-name-driven deserialization of untrusted data.
- Failure means refuse to load that piece, log once, keep the world running.
- Paths: every name that becomes a path is validated (`WorldRegistry.IsValidWorldName`), including names read back from storage. Before `Directory.Delete` / `Move`, `Path.GetFullPath` must stay under the expected root.
- The rules above hold for every reader and writer, not only for chunks: neural models (`NeuralModelStorage`), gesture libraries (`GestureRepository`), scripts and world lists in `PlayerPrefs`. A new writer uses the same temp-file-and-move helper; a direct `FileMode.Create` or `File.WriteAllBytes` on the target file is a defect.
- The file size is checked against a per-format maximum before the file is read into memory. `File.ReadAllBytes` on a file of unknown size is an allocation the file asked for.
- Check collection counts and remaining bytes before allocation, including legacy saves. PlayerPrefs payloads allow 32 MiB, individual strings 1 Mi code units and lists 65,536 strings.

## 8. Scripts Are Creatures with a Budget

Rive scripts are how creatures change the world's rules. The interpreter is a sandbox, and its limits are the world's laws for code.

- The language has no access to files, network, reflection, or Unity objects. New capabilities are added as explicit, validated built-ins or interactors.
- One operation budget per top-level execution, shared by nested calls; never reset on a nested call.
- Recursion depth limit, checked on every script-to-script call.
- Loops count an operation per iteration even with an empty body; loop bounds are overflow-safe (`i <= int.MaxValue` never terminates).
- Arithmetic overflow is defined (wraps or is rejected), never a crash.
- Total wall time and total wait per execution are bounded, not only a single `wait`.
- A script runs with the authority of its author: a terminal command issued from a script goes through the same permission and server path as if the author typed it.
- Variable substitution into commands is token-based, not substring `Replace`.
- Execution state belongs to one execution: operation counter, scope stack and call depth are created per top-level run and passed down. Two scripts running at the same time (one is in `wait` or `get`) never share a counter or a scope.
- Scopes are lexical: a called script sees its parameters and its own variables, not the caller's.
- Built-in functions are inside the budget: a built-in whose cost depends on an argument (`pow`) is O(log n) or charges operations per step.
- The parser has limits checked before and during parsing: source length, token count, nesting depth of expressions and blocks, array literal length. Exceeding one is a parse error, never a stack overflow.
- Waiting for input (`get`) has a timeout, and every wait takes a cancellation token that fires when the world unloads. No script outlives the world it runs in.
- Event handlers (`~on`) are bounded in number and rate, never overlap themselves, and share the limit of concurrent runs. The stored list is checked again when it is loaded.
- Script output is text from a stranger (section 11): bounded line length, rendered without rich text.

## 9. Secrets and What Is Not a Secret

- A key shipped in the client is obfuscation, not security. `EncryptionUtility` protects saves from accidental corruption and casual editing; it does not protect fairness. Fairness is protected by server authority (§2).
- No real secrets in the repository: API keys, tokens, private server addresses, certificates. Server addresses come from configuration, not from prefabs.
- When a remote party can measure timing, compare MACs with `CryptographicOperations.FixedTimeEquals`.
- Do not invent crypto: AES + HMAC (encrypt-then-MAC) or the platform's DTLS, nothing hand-made.

## 10. Transport and Session

- Connection approval is on: protocol version check, payload size limit, ban list, maximum players.
- `ProtocolVersion` changes with every incompatible change of RPCs or NetworkVariables, so mismatched clients are refused instead of desynced.
- Internet sessions use transport encryption (`UseEncryption` with server certificate). LAN-only builds may skip it consciously.
- `EnsureNetworkVariableLengthSafety` on in development builds, so malformed variable payloads are caught.
- The server listens on the interface it needs, not on every interface by default.
- A disconnecting client's pending requests, spawned objects, and budgets are cleaned up.
- Identity across sessions: `OwnerClientId` identifies a connection, not a player. Anything that must survive a reconnect (inventory ledger, bans, ownership of placed objects) needs a stable player identity verified at connection approval; until it exists, such state is session-only and this is stated where it is stored.
- Returning profiles use a server-issued, expiring, single-use challenge on a rejected preflight connection; the retry proves the secret during approval.
- Profile admission checks packet size and a global request budget before creating a challenge or reading a profile.

## 11. Text Is Code for Someone

- TextMeshPro rich text parses `<...>` tags. Text from other creatures (names, speech, script output) and item descriptions are escaped or rendered with `richText = false`.
- Text sent over the network has a byte limit before it is decoded.
- Treat generated text as data. Validate it like any other input before interpreting it as commands, ids, or rule changes.
- Log messages built from untrusted input are truncated and stripped of control characters.

## 12. Fail Closed, Keep Living

The world keeps living even without an observer (PHILOSOPHY §3). It must also keep living with a hostile one.

- Invalid input → refuse, reply with a result code (`WorldEditResult`), continue.
- Exceptions in RPC handlers, loaders, and the interpreter are caught at the boundary; one client never takes down the server.
- No path from remote input to `LogCritical` / `StopApplication`.
- On refusal, the client receives the authoritative state (as `PlaceResultClientRpc`), so it cannot drift into an assumed state.

## 13. Verify the Boundary with Malice

- Every RPC handler has tests with NaN, ±Inf, `int.MinValue`, huge values, wrong ids, out-of-range levels, and calls from a non-owner.
- Every deserializer is fuzzed: random bytes, truncated files, huge lengths, wrong version. Expected result: refusal, no exception escaping, no large allocation.
- Every interpreter limit has a test: infinite loop, empty-body loop to `int.MaxValue`, self-recursion, mutual recursion, maximum waits.
- A spam scenario: one client sends each request kind at 100× the normal rate; the server's frame time and log size stay within budget.
- A replication scenario with three peers (host and two clients): an accepted edit by one client is visible to the other, and to a client that joins afterwards.
- A concurrency scenario for scripts: two executions interleaved through `wait`; neither sees the other's variables or resets its budget.
- Tests live in `Assets/Tests/EditMode`. Today that folder covers the simulation, chunk store and command buffer, the Rive interpreter limits and loader fuzzing (neural models, chunks), plus the pure helpers of the RPC handlers (`RateBudget`, `JumpChargeLimit`); it still has no test that calls an RPC handler or a terminal command (they need a `NetworkManager` or Assembly-CSharp). A change at one of those boundaries adds the first test for it instead of waiting for a suite.
- Static checks that must return nothing, run before a commit that touches networking or storage:
  - `InvokePermission.Everyone` or `RequireOwnership = false` on an RPC outside the registry of section 14;
  - a `ServerRpc` with a `float`, `Vector2` or `Vector3` parameter and no `math.isfinite` in its body;
  - `File.WriteAll*` or `FileMode.Create` on a save path outside the atomic-write helper;
  - `richText = true` on a label that shows text from another creature;
  - a terminal command that changes the world and has no build and session gate (section 3).

---

## 14. RPC Registry

Every RPC of the project is in this table. A new RPC is added here in the same commit; an RPC that is not in the table does not pass review. "Budget" is the server-side limit per client.

| RPC | Arguments (intent) | Server checks | Budget | Result goes to |
|---|---|---|---|---|
| `PlayerController.MoveServerRpc` | direction, input speed, sprint flag | finite; direction clamped to unit length; speed saturated; intent expires after `intentTimeout` | movement budget: `moveRateMargin / sendInterval` per second, burst `moveBurst`, shared with Stop and Jump; excess dropped silently (counted in `refusedEdits`) | all, at `sendInterval` |
| `PlayerController.StopMoveServerRpc` | — | clears the intent; the last direction is kept as the brake direction, speed decays at `Deceleration` | the movement budget of Move | all, at `sendInterval` |
| `PlayerController.JumpServerRpc` | charge 0..1 | finite; saturated; capped by the server time since the last jump (+ `jumpChargeSlack`); grounded, ground consumed | one per ground contact; the movement budget of Move | all |
| `PlayerController.SpeakServerRpc` | tokens, length | length; bit width; cooldown (taken before the energy check); active; alive; energy cost | `SpeechCooldown` | listeners through `SpeechBus` |
| `PlayerController.CraftRequestServerRpc` | up to five object ids with units (`CraftMix`), surroundings | authenticated owner; rate; active and alive; the mix in bounds, equal ids merged, every id a material; the sound units in the stock; a free slot; the surroundings present at the server position; energy; then the time of the last attempt (`PlayerCraft.Try`) | `craftRate` / `craftBurst`; time of the attempt × `craftTimeTolerance`; the host goes through the same budget | owner `CraftResultClientRpc` for every request, also a refused one |
| `PlayerController.TakeApartRequestServerRpc` | object id and quality of one made thing | authenticated owner; rate; id within 16 bits; `ItemQuality.IsValid`; active and alive; the id is the result of a recipe; one unit of that quality in the stock; free slots for all its parts (`PlayerCraft.TakeApart`); the parts and the rolls are the server's | the craft budget; the host goes through the same budget | owner `TakeApartResultClientRpc` for every request, also a refused one |
| `PlayerController.TakeApartResultClientRpc` | server → owner; the thing, the refusal, the units that came back | owner only; the client reads at most `CraftMix.MaxParts` parts | one per request | owner |
| `PlayerController.netKnownRecipes` | server → owner; bits of the recipes the line and the colony know | written by the server, read by the owner alone; a client never names what it knows | on change | owner |
| `PlayerController.netSurroundings` | server → owner; strength of the hearth and of the frost at the body, a byte each | written by the server from its own position of the body, read by the owner alone; a request still has the strength read again | at most once per `surroundingsInterval`, on change | owner |
| `PlayerController.CraftResultClientRpc` | server → owner; the mix, the units that came back, `CraftOutcome` | owner only; the client reads at most `CraftMix.MaxParts` parts | one per request | owner |
| `PlayerController.InventoryLayoutBeginServerRpc` | sequence, slot count | authenticated owner, bounded count matching server slot schema | `layoutRate` / `layoutBurst` | pending owner layout |
| `PlayerController.InventoryLayoutSlotServerRpc` | sequence, slot index, item id, amount, flaw and defect | active sequence, unique bounded index, bounded id, valid amount, a valid `ItemQuality` | bounded by accepted begin and slot count | pending owner layout |
| `PlayerController.InventoryLayoutCommitServerRpc` | sequence | all slots received; server item catalogue, slot rules, stack limits and ledger totals by item and quality, so a layout cannot mend a flawed unit | one per accepted begin | owner profile |
| `PlayerController.InventoryLayoutAcceptedClientRpc` | server → owner; sequence | owner only | one per accepted layout | owner |
| `PlayerController.PlaceRequestServerRpc` | cell, object id, level, palette appearance id | active; alive; reach + latency compensation; server catalog accepts the id for the shape; snapped height against feet; item in the ledger; `WorldEdits.TryPlace`; the server picks the most flawed unit and rolls whether it holds | `editRate` / `editBurst` | owner result; accepted edits to observers |
| `PlayerController.RepaintRequestServerRpc` | cell, level, palette appearance id | active; alive; reach + latency compensation; occupied level; block height against feet; `WorldEdits.TryRepaint` validates the type and catalog. Colors come from opaque server palette entries | `editRate` / `editBurst` | owner result; accepted edits to observers |
| `PlayerController.RepaintResultClientRpc` | server → owner; `WorldEditResult` | — | one result per request | owner |
| `PlayerController.PickUpRequestServerRpc` | cell, level | active; alive; reach + latency compensation; room for maximum yield in host inventory or remote ledger; `WorldEdits.TryPickUp` | `editRate` / `editBurst` | owner result; accepted edits to observers |
| `PlayerController.MineRequestServerRpc` | cell, level, tool object id | the checks of a pick-up; level and id in range; `MiningLaw.CanMine` on the block and tool of the server's catalogue; one tool in the ledger; room; the time runs on the server and reach, life, tool and block are checked until it ends | `editRate` / `editBurst` | owner `MineStateClientRpc`, then the result of a pick-up and `ThingBrokeClientRpc` when the tool wore out; accepted edits to observers |
| `PlayerController.MineStopServerRpc` | — | only drops the caller's own work | none: clears one field | — |
| `PlayerController.PlaceBlueprintRequestServerRpc` | anchor cell, blueprint id | every cell within vertical reach before spending; id within 16 bits; authenticated owner; active; alive; anchor in reach + latency compensation; the id names a registry blueprint that passes `BlueprintInfo.TryValidate`; per cell the single-placement rule (reach, level, occupancy, stock in the ledger where `UsesLedger`), counted cumulatively; all cells pass a dry run or nothing is placed; flawed units are rolled first and only whole ones count as stock; ledger debited per placed cell and per broken unit (`PlayerBlueprint.Try`) | `editRate` / `editBurst`: one unit for the request, the remaining units for the cells, so a blueprint costs one unit per cell | owner result through the row below; accepted edits to observers |
| `PlayerController.BuildRequestServerRpc` | — (the act `Build` of the player's mind) | authenticated owner; active; alive body in a civil colony with a site board; `buildingsEnabled`; then the agent rule runs on the body: the nearest site of the colony that needs a cell, or a new site developed from the body genes when material is in the ledger; one cell placed in reach + latency compensation from the ledger stock, or the stalest cell mended; `buildingEnergyPerCell` paid from the body (`PlayerBuilding.Try`) | `buildRate` / `buildBurst`; a request over the budget is dropped and counted (`refusedEdits`) | owner `BuildResultClientRpc` for every request, also a refused one; accepted edits to observers |
| `PlayerController.BuildResultClientRpc` | server → owner; `PlayerBuildResult` code | — | one per request | owner |
| `PlayerController.RestRequestServerRpc` | wanted state (bool: start or end the rest; the act `Rest` of the player's mind) | authenticated owner; profile ready; a live active body; a start needs no hunger block (`CreatureCore.RestBlockedByHunger` on the genes of the body); a request that repeats the current state changes nothing | `restRate` / `restBurst`; a request over the budget is dropped and counted (`refusedEdits`); also ended by a move request above `movementMinimum`, hunger and death | owner `RestResultClientRpc` for every request, also a refused one |
| `PlayerController.RestResultClientRpc` | server → owner; `RestResult` code, resting flag | the client drops a code above `NotReady` | one per request and one per rest the server ended on its own | owner |
| `PlayerController.PlaceBlueprintResultClientRpc` | server → owner; anchor, blueprint id, placed count, first failed cell, refusal, edit and placement codes, the units spent by quality | — | one per request, also a refused one | owner |
| `PlayerController.SkillGraphCommandServerRpc` | op (build, prune, restore, toggle auto, sync, invest), skill indices u and v | profile ready, alive owner, op below `SkillCommandOp.Count`. Invest requires v = 0, u open or available in the root component, no pruned vertex, finite bounded balance covering the server step. Edge operations require indices below the atlas count and different; edge in the atlas potential frame; one open endpoint for a build; edge points, bridge and island rules of `SkillGraphTopology`; active; alive; identity from the transport | `skillCommandRate` / `skillCommandBurst`; the host goes through the same budget | owner only, through the two rows below |
| `PlayerModelView.RequestCameraServerRpc` | — | owner from transport | one camera per owner | owner visibility, server retains spawn |
| `PlayerController.UpdateClientPositionClientRpc` | server → clients | — | `sendInterval`, skipped when unchanged | all |
| `PlayerController.SkillTopologyClientRpc` | server → owner | — | sent when `PlayerSkillGraph.StateVersion` changes; resent on a sync request | owner |
| `PlayerController.SkillLevelsClientRpc` | server → owner | — | every `SkillReplicateInterval`, skipped when the 16-bit levels, peaks, root and XP pool did not change | owner |
| `PlayerController.CourtServerRpc` | — (the act `Court` of the player's mind) | authenticated owner; `CourtGate.Evaluate`: body present, alive, no court window open, in a civil colony with a free slot (`ColonyPopulation.HasFreeSlot`, as the birth rule), with energy and health for the birth cost by `CreatureCore.CanReproduce`, as the agent hint; then the window opens and the birth is queued, and `ColonyPopulation` runs the agent birth rule with the player body as parent (costs, reserves, consent, incompatibility, loci) | `courtRate` / `courtBurst`; one court window of `courtHoldSeconds` per accepted request; a request over the budget is dropped and counted (`refusedEdits`) with no reply | owner `CourtResultClientRpc` for every request that passed the budget; birth log and colony stats |
| `PlayerController.CourtResultClientRpc` | server → owner; `CourtResult` code | — | one per request that passed the court budget | owner |
| `PlayerController.CourtOutcomeClientRpc` | server → owner; `BirthOutcome` code (born, a `BirthFailure` plus one, or not attempted) | — | one per queued court, sent when the birth ran at the tick window close | owner |
| `PlayerController.BodyChangedClientRpc` | server → owner; heir found (bool), death cause (byte) | owner only; the server already dropped the inventory and moved the body; the owner empties its remote inventory view and shows a message; an unknown cause byte reads as unknown | once per death of the body, host owner included | owner |
| `PlayerController.DepositFuelRequestServerRpc` | object id (the item to give the nest) | id within 16 bits; authenticated owner; active; body alive and in a civil colony; server position inside the nest (`CreatureCore.AtNest`, as agents); the id is fuel by `ObjectSensor.IsFuel` or non-toxic food by `PlayerFuelDeposit.IsStorable`, or rock by `ObjectSensor.IsStone`; one item in the ledger where `UsesLedger`, a sound one for the stores; then one item is debited and `CreatureCore.DepositFuel` runs or the nutrition enters `Nest.Storage` or the blocks enter `NestState.Stone`, as `PutCommand` does for an agent | `depositRate` / `depositBurst`; the host goes through the same budget | owner result through the row below |
| `PlayerController.DepositFuelResultClientRpc` | server → owner; object id, result code, flaw and defect of the unit spent | — | one per request | owner |
| `PlayerController.FightRequestServerRpc` | act (strike, lunge, guard, dodge), direction, seconds of the hold | act below `FightAct.Count`; direction finite and normalised; hold finite, cut to the curve and to the time since the last blow; authenticated owner; active; alive; no lunge running; cooldown and energy of the body's tuning; the server picks the target in reach + latency compensation inside `strikeArcDegrees` and computes the damage; the dodge roll is on the server | `fightRate` / `fightBurst`; a request over it is dropped and counted (`refusedEdits`) | owner `FightResultClientRpc`; all `FightPoseClientRpc`, `FightBlowClientRpc` |
| `PlayerController.FightResultClientRpc` | server → owner; act, `FightResult` code, seconds until the act is ready | the client drops unknown codes | one per request within the budget | owner |
| `PlayerController.FightPoseClientRpc` | server → clients; act, direction, reach | the client drops an unknown act | one per accepted act | all |
| `PlayerController.FightBlowClientRpc` | server → clients; `BlowOutcome`, place, damage, whether the player was struck | the client drops an unknown outcome and a damage that is not finite | one per blow dealt to or by a player, bounded by attack cooldowns | all |
| `PlayerController.EatRequestServerRpc` | object id, owner slot (echo only), flaw, defect | valid quality and matching stock on server; id within 16 bits; authenticated owner; body alive; the id is plant or toxic food with an item (`PlayerEating.IsEdible`); stomach below `SatedFill`; one item in the ledger where `UsesLedger`; then the stomach takes `EatEnergyFood` times the diet yield | `eatRate` / `eatBurst`; the host goes through the same budget | owner `EatResultClientRpc` for every request, also a refused one |
| `PlayerController.EatResultClientRpc` | server → owner; object id, echoed slot, result code, flaw and defect of the unit spent | — | one per request | owner |
| `PlayerController.ForageRequestServerRpc` | — (the act `Eat` of the player's mind) | authenticated owner; body alive; stomach below `SatedFill`; the server picks the source at the server position by the agents' order (`PlayerForaging.Try`): food in `eatRange`, the own nest store above the juvenile reserve, a foreign store inside its nest, a critter in `AttackRange`; the hit roll is on the server | `eatRate` / `eatBurst`, shared with eating an item; a request over it is dropped and counted (`refusedEdits`) | owner `ForageResultClientRpc` |
| `PlayerController.ForageResultClientRpc` | server → owner; `ForageResult` code | — | one per request within the budget | owner |
| `PlayerController.SetHeldServerRpc` | object id of the held item, or none, and its quality (`netHeldObject`, id and quality key, and `netHeldFlame` are server-written) | id within 16 bits; `ItemQuality.IsValid`; authenticated owner; active; body alive; the id is a flame, a weapon or a tool (`HeldFlame.HasUse`); one item of that quality in the ledger where `UsesLedger` (`HeldFlame.Validate`); a refusal sets none; the server clears it when the body dies or the ledger runs out; strength, cost, heat and wear come from the server's catalogue | `heldRate` / `heldBurst`; an excess request is dropped and counted (`refusedEdits`), no reply | `netHeldObject` and `netHeldFlame` replicate to every client |
| `PlayerController.ThingBrokeClientRpc` | server → owner; object id and quality of one unit that wore out | owner only; the server has rolled the wear and debited the ledger | at most one per landed blow, heat step or mined block | owner |
| `PlayerController.MarkRequestServerRpc` | task or danger signal | `ColonyMarks.IsRequest` accepts only fuel, food or danger; authenticated owner; active; body alive, in a civil colony and inside its nest at the server position; danger writes only `NestDangerMark` through `ColonyMarks.TryWarn`; tasks require a need above zero from the warmth at the server position and the nest storage (`ColonyTaskBoard.Need`, as for an agent); shared per-poster cooldown `taskPostCooldown`, started only by an accepted post | `markRate` / `markBurst`; the host goes through the same budget | owner result through the row below |
| `PlayerController.MarkResultClientRpc` | server → owner; kind, accepted | — | one per request | owner |
| `PlayerController.ColonyNeedsClientRpc` | server → owner; the colony needs reading rounded to its quantum (`ColonyNeedsPacket`) | owner only; the client drops a packet that fails `ColonyNeedsCodec.TryDecode`: kind in range, finite and bounded numbers, counts within `BlueprintInfo.CellCap`, known flags | every `needsReplicateInterval`, only when the quantized reading changed; nothing for a body outside a civil colony, one empty packet when it leaves one; the host reads locally | owner |
| `PlayerController.BoardWatchServerRpc` | open or close the colony board (bool) | authenticated owner; profile ready; read only; closing is always taken; every packet is built only for a live member of a civil colony within `boardReach` of its board at the server position (`ColonyBoard.Check`) | the market budget for an opening | owner `ColonyBoardClientRpc` every `boardViewSeconds`, only on change |
| `PlayerController.ColonyBoardClientRpc` | server → owner; a `ColonyBoardPacket`: tasks, sites, known places and state of the own colony, or only the reason it is closed | the client decodes it with `ColonyBoardPacket.TryDecode` and drops a packet outside its bounds | while watched, on change | owner |
| `PlayerController.BoardPlacesClientRpc` | server → owner; colony id, emblem, position and bounded standing site positions for at most `ColonyBoard.MaxPlaces` boards; boards and sites within `boardSight` of the body | the client drops a list that fails `ColonyBoard.TryDecodePlaces` | at most every `boardPlacesSeconds`, on change | owner |
| `PlayerController.ChronicleWatchServerRpc` | open or close the chronicle (bool) | authenticated owner; profile ready; read only; closing is always taken; only the sender's own line is read | the market budget for an open | owner `ChronicleClientRpc` every `chronicleViewSeconds`, only when it changed |
| `PlayerController.ChronicleClientRpc` | server → owner; deed bits, generation, living descendants, rounded distance of the nearest one | owner only; the client masks unknown bits and drops a generation below 1, a negative count or a distance that is not finite | while watched, on change | owner |
| `PlayerController.TornadoClientRpc` | server → owner; `TornadoPacket`: server simulation time, at most `AirMath.MaxTornadoes` tornadoes (place, velocity, strength, seed) | remote owner only; the client drops a packet that fails `TornadoPacket.TryDecode`: finite and bounded numbers, count in range | every weather step while a tornado lives and once after, else every `weatherClockSeconds` | owner |
| `PlayerController.DeedClientRpc` | server → owner; one `Deed` code | owner only; the client drops an unknown code | once per deed of a line | owner |
| `PlayerController.PlaceResultClientRpc` | server → client; result codes, flaw and defect of the unit spent | — | one per request | owner |
| `PlayerController.MarketOrderServerRpc` | object id, side, quantity, limit price (an offer, never a balance) | authenticated owner; `economyEnabled`; active; alive body at a trading place at the server position (`MarketTerminals.CanTradeAt`: a civil nest, a trading post or a standing market terminal within `terminalReach`); the id is in `economyGoods` and has an item; side known; quantity and price inside `maxOrderQuantity` / `maxOrderPrice`; a sell has the sound items in the ledger where `UsesLedger`; a buy has the money and, where `UsesLedger`, the room; `maxLotsPerOwnerPerGood` (`PlayerMarket.CheckOrder`, `ExchangeService.Place`) | `marketRate` / `marketBurst`, shared with cancel and query; the host goes through the same budget | owner `MarketResultClientRpc` for every request, also one over the budget |
| `PlayerController.MarketCancelServerRpc` | lot id | authenticated owner; active; alive body at a trading place; the lot exists and belongs to the sender | the market budget | owner `MarketResultClientRpc` for every request |
| `PlayerController.MarketQueryServerRpc` | object id, or below zero for all goods | authenticated owner; `economyEnabled`; the id is in `economyGoods`; read only, from any place | the market budget; a request over it is dropped and counted (`refusedEdits`) | owner `MarketLineClientRpc`: one per good, or the quote, the five best lots of each side and the sender's own lots |
| `PlayerController.MarketResultClientRpc` | server → owner; action, object id, reserved and taken units, result, lot id, filled units | — | one per order or cancel, and one per lot that filled or expired | owner |
| `PlayerController.MarketGoodsClientRpc` | server → owner; object id, units bought or returned | remote owner only; the server ledger already holds them | one per delivery | owner |
| `PlayerController.MarketLineClientRpc` | server → owner; a quote or a lot line; a lot id only for the owner's own lots | — | per query | owner |
| `PlayerController.MarketWatchServerRpc` | object id to show in the market panel, or below zero to stop | authenticated owner; `economyEnabled`; the id is in `economyGoods`; read only; stopping is always taken | the market budget for a start; a request over it is dropped and counted (`refusedEdits`) | owner `MarketViewClientRpc` every `marketViewSeconds`, only when the packet changed |
| `PlayerController.MarketViewClientRpc` | server → owner; a `MarketPacket`: balance, references, history of one good, depth, own lots | the client decodes it with `MarketPacket.TryDecode` and drops a packet outside its bounds | while watched, on change | owner |
| `PlayerController.DealServerRpc` | deal verb, target, subject, rate or price, position, seconds, amount | authenticated owner; known verb; finite numbers, non-negative amount; active alive body; the verb's book checks flag, parties, bounds and money (`DealDesk.Submit`); a caravan raid checks reach and stomach (`CaravanRaid.Try`) | the market budget; a raid also the eating budget | owner `DealResultClientRpc` for every request, also one over the budget |
| `PlayerController.DealResultClientRpc` | server → owner; verb, result, deal id, money | — | one per request | owner |
| `PlayerController.DealViewServerRpc` | deals tab to list once or to watch, or below zero to stop | authenticated owner; known tab; read only; stopping is always taken | the market budget for a start | owner `DealViewClientRpc`, repeated on change while watched |
| `PlayerController.DealViewClientRpc` | server → owner; a `DealPacket`: balance and the rows of one tab | the client decodes it with `DealPacket.TryDecode` and drops a packet outside its bounds | per request, then on change | owner |
| `PlayerController.CodexReadServerRpc` | read session | authenticated owner, active body, server resolves current nest and public codex, no debit | separate read budget, one per `codexReadSeconds`, burst 1 | owner only |
| `PlayerController.CodexReadClientRpc` | server → owner, session and bounded reading | open session only, version, axis count, length, finite values, increasing ids, at most 256 records | one per admitted read | owner |
| `PlayerController.LobbyServerRpc` | action, law id or axis, law delta (propose), energy, money offered, expected colony and request serial | authenticated owner; serial zero for terminal, otherwise require a fresh serial and check colony and proposal energy again; known action; delta at most one value per axis; finite energy; active alive body; inside the nest of a civil colony at the server position; the offer covers the colony's price and the sender has it; colony storage stays above `codexMinColonyStore`; the codex applies its own checks (`Lobby.TryOffer`) | the market budget | owner `LobbyResultClientRpc` for every request, also one over the budget |
| `PlayerController.LobbyResultClientRpc` | server → owner; result, codex error, law id, offer, asked price, serial | serial zero goes to the terminal, a matching pending serial to the Laws window once | one per request | owner |
| `PlayerController.CasinoServerRpc` | verb (info, spin), cell and level of the machine, lines, coins per line; never a house, a win or a position | in this order: authenticated owner; market budget; `casinoEnabled` and `economyEnabled`; active alive body; joined economy; a standing object with `IsSlotMachine` at the cell; the cell within the reach of a pick-up at the server position; lines 1, 3, 5 or 9 and coins from 1 to `slotMaxCoins` (`SlotLaw.IsLegal`); `slotSpinSeconds` of simulation time since the last spin; the sender has the cost; the house covers the top win of it (`SlotMachine.TrySpin`). The house follows from the cell (`SiteServices.HouseAt`); all rolls on the server | the market budget; one spin per `slotSpinSeconds` | owner `CasinoResultClientRpc` for every request, also one over the budget |
| `PlayerController.CasinoResultClientRpc` | server → owner; a `SlotPacket`: verb, result, win, balance, greatest cost covered, colony of the house, rolled grids (at most `slotFreeGames` + 1 of 15 bytes, 165 bytes at the hard bound) | the client decodes it with `SlotPacket.TryDecode` and drops a wrong length, a symbol above 7 and any field outside its bounds | one per request | owner |
| `PlayerController.PickUpResultClientRpc` | server → client | — | one per request | owner |
| `PlayerController.ProfileHelloClientRpc` | server → owner; persistent world UUID, optional legacy world name, and random challenge | bounded fixed strings, validated UUID and legacy name, and challenge | once per profile handshake | owner |
| `PlayerController.ProfileAuthServerRpc` | empty id and proof for a new profile | ownership; one-time expiring challenge; nonempty ids refused | one per connection | owner response or disconnect |
| `PlayerController.ProfileIssuedClientRpc` | server → owner; new id and token | owner saves credentials for the named world | once for a new profile | owner |
| `PlayerController.ProfileReceiptServerRpc` | credential saved | ownership; pending issuance required | once per issuance | owner state |
| `PlayerController.ProfilePositionClientRpc` | server → owner; restored or new-body position | finite position | once per restore and once per change of body | owner |
| `PlayerController.ProfileInventoryBeginClientRpc` | server → owner; slot count | bounded slot count | once per restore | owner |
| `PlayerController.ProfileInventorySlotClientRpc` | server → owner; slot, item, flaw and defect | index, amount, fixed string, duplicate and `ItemQuality` checks | once per slot | owner |
| `PlayerModelView.NotifyCameraCreatedClientRpc` | server → clients | — | one per camera | all, only the matching owner activates the camera and listener |
| `AgentSnapshotStream` named message `ravine.agents` | server → clients; no client input | the area of interest is the server's own position of the player; the client checks sender, length, version, count, time to live, finite origin, emblem range, id > 0 | one message per ≤ 64 agents; `snapshotAgentsPerTick` per client per `snapshotInterval`; client pool is `maxPopulation + PredatorCount` | each client, by its own area |
| `CaravanSnapshotStream` named message `ravine.caravans` | server → clients; no client input | the area is the server's position of the player; the client checks sender, length, version, count, time to live, finite values, kind, seller emblem range, id > 0 | one message of ≤ 32 caravans per client per `snapshotInterval` | each client with a caravan near |
| `TransitSnapshotStream` named message `ravine.transit` | server → clients; no client input | the area is the server's position of the player; the client checks sender, length, version, count, time to live, spanIndex bounds, finite `u` in `[0, 1]`, dwell flag `0/1`, passenger/cargo counts, reserved byte `0`, id > 0 | paged in packets of ≤ 64 carriages per client per `transitSnapshotInterval` | each client with a carriage within `transitSnapshotRadius` |
| `TransitSnapshotStream` named message `ravine.transit.net` | server → clients; no client input | the client checks sender, length, version, revision `>= 0`, stop count in `[0, MaxTransitStops]`, seeded flag `0/1`, unique positive colony ids, valid loop orders, finite bounded coordinates | once per connected client per contract revision (`ReliableFragmentedSequenced`) | all remote clients |
| `SnapshotSubscriptions` named message `ravine.fire.request` | client → server; chunk key and load token | connected player; chunk near its server position; fixed length; bounded subscriptions | per-client rate and burst | requesting client |
| `FireSnapshotStream` named message `ravine.fire.snapshot` | server → clients; chunk revision and bounded fragments | client checks sender, load token, lengths, counts, cells and finite values | changed chunks and requested chunks | clients |
| `WorldSnapshotStream` named message `ravine.world.snapshot` | server → clients; chunk revision and bounded fragments | client checks sender, load token, fragment lengths, revision, flags and complete chunk contents | chunks found changed by `ChunkData.Version` at most once per `snapshotMinInterval`; `snapshotBytesPerFrame` shared round-robin by client | subscribed clients |

The table states what the code does, not what it should do.

## 15. Accepted Exceptions

An exception is a decision, with a reason and a condition under which it ends. Everything else that departs from sections 1–13 is a defect.

| Exception | Where | Reason | Ends when |
|---|---|---|---|
| The host is not checked against the item ledger | `PlayerController.UsesLedger` | The host's inventory already lives in the server process; a check there protects nothing | A dedicated server exists |
| The host process can be patched to bypass every server check | design (listen-server) | Server code runs on a player's machine | A dedicated server exists |

## 16. Build and Supply Chain

- Release builds use IL2CPP on every platform. A Mono build decompiles to source; it is acceptable for development only.
- The terminal, debug commands and debug dashboards are compiled out of release builds or gated as section 3 requires. "Not reachable from the UI" is not a gate.
- Vendored packages and native libraries are updated deliberately: the version and the source are recorded when a package is added or changed, and a binary without a known origin is not committed.
- A model or asset downloaded at runtime is a file from a stranger (section 7): fixed host, size limit, checksum when the publisher provides one.
- Logs are data that leaves the machine when a player shares them: no secrets, no full paths of the user profile, no contents of other players' messages beyond what section 11 allows.

## 17. Reporting a Vulnerability

A vulnerability that affects other players (a remote client breaks equality or the world directly, or denies service with RPC spam) is reported privately to the maintainer, not in a public issue and not in the repository, with the steps to reproduce and the commit it was seen on. The fix lands together with its test from section 13. Gaps that need a crafted local file or a local-only action may be filed as ordinary issues.

---

## Catalog: Threat → Defense

| Threat | Defense |
|---|---|
| Client sends an absolute value (currency, force, position, speed) | Send intent only; server computes value from its own state and rules |
| Client sends NaN / Inf | `math.isfinite` on every float argument before use |
| Client sends an id or level out of range | Reject against catalog and constants; reply with a refusal code |
| Client names another client in an argument | Use `SenderClientId` / `OwnerClientId`; ignore identity arguments |
| Non-owner calls a state-changing RPC | `RequireOwnership = true`; no `InvokePermission.Everyone` on per-object state |
| RPC spam multiplies speed, regen, or acceleration | Server-measured `dt`, clamped; per-client cooldown or token bucket |
| RPC spam spawns objects | One instance per owner; check before `Instantiate` |
| RPC spam fills logs or disk | Counters + rate-limited summary; async buffered log writes |
| Cheap request triggers expensive work | Budget per client per tick; coalesce into dirty flags |
| Edit far from the actor | Reach check on the server's position + tolerance + bounded latency compensation |
| Host uses a debug command in a shared session | Debug commands compiled out of release; refused while remote clients are connected |
| Crafted file with huge length | Compare with remaining stream and expected shape before allocating |
| Crafted file with NaN weights or heights | `math.isfinite` at load; refuse the block |
| Crafted file with unknown ids | Catalog check at load |
| Truncated save after a crash | Temp file + atomic move |
| Path traversal through a name | Validate the name; `GetFullPath` under root before delete or move |
| Script infinite loop or empty-body loop | Per-iteration operation count; overflow-safe bounds |
| Script recursion | Depth limit; one shared operation budget per top-level execution |
| Script long-running through waits | Total wall-time budget per execution |
| Script gains terminal powers of the local player | Commands from scripts go through the author's permissions and the server path |
| Rich-text tags in names, speech, item descriptions | Escape `<` or `richText = false` |
| Generated text used as an instruction | Treat as untrusted text and validate it like any other input |
| Mismatched client version | Connection approval with `ProtocolVersion` |
| Eavesdropping on an internet session | Transport encryption (DTLS) |
| Secret or private address in the repository | Configuration outside the repo; rotate if leaked |
| Timing attack on a MAC check | `CryptographicOperations.FixedTimeEquals` |
| Accepted edit is visible only to the requester | Replicate the consequence to every observer; reply to the owner is only an acknowledgement |
| Late joiner sees the generated world, not the edited one | Send current state of observed chunks on join |
| Reset request (stop, cancel) skips a server-enforced rate | Route it through the same integration as the action it cancels |
| Cheap RPC flooded without limit | Per-client budget on every RPC, generous for cheap ones |
| Client lies about elapsed time (charge, craft duration) | Compare with server time between the two requests |
| Built-in function with cost proportional to an argument | O(log n) algorithm or operations charged per step |
| Two scripts share interpreter state | Counter, scopes and depth per top-level execution; lexical scopes |
| Deeply nested or huge script source | Limits on length, tokens, nesting and literal size; parse error instead of stack overflow |
| Script waits for input forever or outlives the world | Timeout on input; cancellation token tied to the world |
| Crash in the middle of saving a model, gesture library or script | Temp file + atomic move for every writer |
| Huge file read into memory before any check | Size limit per format before reading |
| Session-only state treated as a player's property | Stable identity at connection approval; otherwise state it is session-only |
| Decompiled client build | IL2CPP for release; no reliance on client secrecy |
| Debug command present in a release build | Compiled out or gated by build and session |
| Unknown binary in a vendored package | Recorded version and source; no binaries of unknown origin |

---

## Procedure for the AI

1. Determine whether the code is at a trust boundary (section 1): RPC handler, file reader, interpreter, text renderer. If it is not, the data is trusted; do not add checks to hot paths.
2. If it is an RPC: confirm the argument is intent, not a result (section 2); identity from the transport; ownership required; the consequence reaches every observer, not only the owner. Add or update its row in the RPC registry (section 14).
3. Check that no power is given to one creature only (section 3), including the host and debug commands. An exemption is either in the table of section 15 or it is removed.
4. Validate every argument at the boundary: finite, range, catalog, length (section 4); zero-alloc on the success path.
5. Make sure frequency cannot become power: server clock and per-client budget (section 5), for cheap and reset requests too.
6. Bound every resource the input controls: spawns, allocations, logs, file sizes, script operations (section 6).
7. For loaders and writers of any format: size limit before reading, header, lengths before allocation, finite floats, atomic writes, path under root (section 7).
8. For the interpreter: state per execution, shared budget across nested calls, depth limit, per-iteration count, budgeted built-ins, parser limits, bounded total time with cancellation (section 8).
9. On failure: refuse, return the authoritative state, keep the world running (section 12).
10. Add malicious-input tests for the boundary that changed and run the static checks (section 13).
11. Boundary checks are O(1) and count as correctness: they are never traded away for performance, they are made cheap.

---

*The world belongs to everyone who lives in it, and therefore to no one alone.*
