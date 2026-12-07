# Inventory, craft, items, UI

Root: `Assets/Scripts/Model/InventoryModel/`, `Assets/Scripts/UI/`, `Assets/Scripts/ScriptableData/Item/`.
Assemblies: `Inventory`, `UIInventory`, `Info`. Tests: `Assets/Tests/EditMode/CraftModelTests.cs`.

## Entry points

| Type | File | Role |
|---|---|---|
| `InventoryModel` | `Assets/Scripts/Model/InventoryModel/InventoryModel.cs` | Pure model: slots, stacks |
| `EventDrivenInventoryProxy` | `Assets/Scripts/Model/InventoryModel/EventDrivenInventoryProxy.cs` | Wrapper that raises added / removed / changed events |
| `CraftModel` | `Assets/Scripts/Model/InventoryModel/CraftModel.cs` | Recipes (`CraftRecipe`), matching; shared catalogue `CraftModel.Shared` |
| `UIInventory` | `Assets/Scripts/UI/Inventory/UIInventory.cs` | Inventory view (`ISetAble`); listens to the player's place and pick-up events |
| `HudMessage`, `HudText` | `Assets/Scripts/UI/Inventory/HudMessage.cs`, `HudText.cs` | Centred non-blocking message on unscaled time and its English string table; succession message |
| `ColdHintPresenter`, `ColdHintRule` | `Assets/Scripts/UI/Inventory/ColdHintPresenter.cs`, `ColdHintRule.cs` | One cold-night hint per session from state: night, outside a nest, drain above 1 |
| `DamageFlash` | `Assets/Scripts/UI/Inventory/DamageFlash.cs` | Short flat tint on owner damage |
| `InventoryMirror` | `Assets/Scripts/UI/Inventory/InventoryMirror.cs` | Consumes by item id across slots, once per call; `SpendReservation` holds stock for requests in flight |
| `DevBlockGrant` | `Assets/Scripts/UI/Inventory/DevBlockGrant.cs` | Editor and development builds only: pure top-up of the `SolidBlock` item to `UIInventory.devBlockCount` |
| `ControlHintsPanel` | `Assets/Scripts/UI/Hints/ControlHintsPanel.cs` | Non-modal bottom-left strip: control hints and the ambient body cue (section Control hints) |
| `SolidBlockTool` | `Assets/Scripts/Editor/SolidBlockTool.cs` | Menu Tools/Ravine/Dev/Create Test Block: placeable `SolidBlock`, `SolidBlock2x1x1`, `SolidBlock2x2x2` |
| `EmberTool` | `Assets/Scripts/Editor/EmberTool.cs` | Menu Tools/Ravine/Dev/Create Ember: unplaceable item `Ember` whose `ObjectInfo` has `emitsWhenHeld` (held in the active hotbar cell) |
| `WorldEditFeedback` | `Assets/Scripts/UI/Inventory/WorldEditFeedback.cs` | Local human only: refusal marker with a short reason and `UISoundSystem.PlayDeny`; pick-up icon flight to the slot |
| `CraftService` | `Assets/Scripts/UI/CraftService.cs` | Checks recipes, drives the progress bar, reports a remote player's craft to the server |
| `CraftPresenter` | `Assets/Scripts/UI/CraftPresenter.cs` | Presenter of the craft panel |
| `UIDragger` | `Assets/Scripts/UI/Inventory/UIDragger.cs` | Drag and drop, mouse and touch |
| `ItemDescriptionRegistry` | `Assets/Scripts/ScriptableData/Item/Description/ItemDescriptionRegistry.cs` | Per observer cache of procedural descriptions; falls back to `info.description` |
| `ItemDescriber` | `Assets/Scripts/ScriptableData/Item/Description/Lore/ItemDescriber.cs` | Composes up to three sentences from lore phrases by observer expertise, doubt and lens |
| `ItemLoreRepository` | `Assets/Scripts/ScriptableData/Item/Description/Lore/ItemLoreRepository.cs` | Loads, validates, merges and caches `ItemLore` and groups (LRU) through `IItemLoreSource` |
| `ItemLoreImporter` | `Assets/Scripts/Editor/ItemLoreImporter.cs` | Menu Tools/Ravine/Items: import lore, dry run, coverage |
| `InfoManager` | `Assets/Scripts/ScriptableData/Item/InfoManager.cs` | Access to item data assets |

## Data flow

1. The player's `EventBusComponent` raises place and pick-up events; `UIInventory` updates the model through the proxy.
2. `CraftService` matches the craft grid against `CraftModel.Shared`; recipe indices are the same on client and server.
3. For a remote player the craft is also sent with `PlayerEntity.RequestCraft`; the server validates it against `PlayerItemLedger`.
4. The server validates UI slot layouts against slot kinds, item limits and ledger totals before saving them.
   Old profiles without layouts initialize items in storage slots.
5. The server side of placement and pick-up is in `docs/map/player-net.md`.
6. A fuel deposit or a blueprint reserves its stock at send time (`IPlacementSource.TryReserveObjects`); the result event releases it.
   `UIInventory` consumes one unit on an Ok `DepositResultEvent`, and the first `Placed` cells' materials on `PlaceBlueprintResultEvent` (`BlueprintInfo.Tally`).
7. Use in the item context menu (RMB on a slot): `UIItemContextMenu` asks `IItemUse` (`UIInventory`); food goes to `PlayerController.RequestEat`, `EatResultEvent` consumes one unit.

## Item data

- Item types and slots: `InventoryItemInfo.cs`, `InventorySlot.cs`, `SlotKind.cs`, `InventoryItemState.cs` in the model folder.
- Item assets: `Assets/Scripts/ScriptableData/Item/ItemInfo/`. Classes: `Assets/Scripts/ScriptableData/Item/DataItems.cs`, `ItemClass.cs`.
- Description, title and icon live in the `InventoryItemInfo` asset; an item without own behaviour needs no class.
- `InventoryTypeCache.Resolve` maps `InventoryItemInfo.id` to a class of that name, else to `DefaultItem` (`Assets/Scripts/ScriptableData/Item/DefaultItem.cs`).
- A class of its own is needed only for behaviour (`ItemClass.TryUse`); its name must equal the item id.
- Editor tools: `Assets/Scripts/Editor/ItemPipelineValidator.cs` (menu Tools/Ravine/Items, runs before play and build), `ItemWizardWindow.cs`.
- Validate And Fix fills safe gaps: registry, DataItems, ids, titles, stack size; missing prefab or icon gets a placeholder from `ItemPipelineStubs`.
- `LegacyObjectInfoMigration` restores prefab and item of ObjectInfo assets saved with the old field names (`_prefab`, `_iteminfo`).
- A spawn profile missing from MapGenerator is only reported: removing it from the list is how a profile is switched off.

## Item descriptions

- Data: one JSON file per item in `Assets/Resources/ItemLore/<itemId>.json`, written offline by an AI; no model or network call at runtime.
- Groups: `Assets/Resources/ItemLore/groups/<groupId>.json` have the shape of an item file; the item's `species` (narrow) and `genus` (broad) name them.
- `Assets/Resources/ItemLore/meta/index.json` is a `LoreIndex`: per item id a name, number, `species` and `genus`; it is the only link from an item to its groups.
- `ItemLoreRepository.TryGet` merges layers item, species, genus: the nearest facet with an `id` wins, farther facets with other ids are added.
- An item with no own file is described from its groups under the name and number of its index entry; an item in neither place falls back to `info.description`.
- Types in `Assets/Scripts/ScriptableData/Item/Description/Lore/`: `ItemLore` (`ItemNames`, `Facet`, `WrongBelief`, `Impression`), `KnowledgeLevel`, `LoreVocabulary`.
- `ItemLoreValidator` checks mechanics only (shape, counts, banned words); style and truth are read by a human.
- Authoring prompts for the AI that writes lore files: `docs/lore_authoring/` (LORE_1 system prompt, LORE_2 item and group request forms, LORE_3 repair prompt).
- `ResourcesLoreSource` is the only `IItemLoreSource`; an item id that is not letters, digits, `_` or `-` is refused before it becomes a path.
- `ExpertiseKnowledgeSource` maps the expertise tier and the facet rank (by salience) to a `KnowledgeLevel`; an empty level steps down to the next.
- `ItemDescriptionRules` holds the thresholds (0.8 / 0.5 / 0.2 for expertise and for doubt), `maxFacets`, `cacheSize` and the English connector texts.
- `PhraseComposer` builds sentences: article, em dash, hedge and rumor source prefixes, capitalisation, and strips `<>{}`.
- `FolkloreMemory` keeps the chosen variant per observer, item, facet and level, so the same creature reads the same words.
- The random source is a `Func<int, int>`: `UIDragger` passes `RavineRandom.RangeInt`, tests pass a scripted function.
- `PlayerContext.Lens` picks the impression of the last sentence; `MainComponent.GetPlayerContext` returns the stub `curious`.
- `ItemLoreImporter.Import` takes a folder with item files, a groups subfolder and an index file; it writes only files that pass the validator and merges the index by item id.
- `DryRun` writes nothing; `CheckCoverage` lists items without lore, items fed by groups only, index entries without an item or group, and group phrases that contain a member's name.

## Other UI

- Settings and world list: `Assets/Scripts/UI/Settings/` — `SettingsUI`, `SettingsCarousel`, `WorldManagerUI`, `WorldSettingsUI`, `WorldItemUI`.
- Pause: `Assets/Scripts/GameSceneManagerSystem/Menu/PauseUI.cs`.
- Console input focus: `Assets/Scripts/UI/Console/AlwaysFocusedInput.cs`; the console itself is `docs/map/terminal.md`.

## Invariants

- The inventory model has no Unity or UI dependency.
- Item identity is `InventoryItemInfo.id`, not the C# type: stacking, `HasItem`, `Remove` and saves compare ids; ids are never renamed after release.
- `InfoManager` keys `DataItems` by id; an asset missing from `DataItems` cannot be loaded from a save.
- Recipe indices are part of the client / server contract: reordering `CraftModel.Shared` breaks remote crafting.
- Lore files are untrusted input: validated on import and again on load, rendered with `<>{}` removed (`docs/SECURITY.md` sections 7 and 11).
- UI is not a hot path; clarity over speed (`docs/OPTIMIZATION.md` section 17).

## Hot paths

None.

## Skill graph view

- Runtime UI Toolkit (the only one in the project, the rest is uGUI): `Assets/Scripts/UI/SkillGraph/`, assembly `UIInventory`.
  Style: `Assets/Resources/UI/SkillGraph.uss` over the tokens of `Assets/Resources/UI/DesignTokens.uss`, loaded first; rules: `docs/UI_STYLE.md`.
- `SkillGraphPanel`: MonoBehaviour created and destroyed by the `~skills` command; `UIDocument` with a fallback `PanelSettings` when none is assigned; the tree is built in C#.
- `SkillGraphCanvas`: pan by drag with pointer capture, zoom by wheel, edges in `generateVisualContent` (`Painter2D`), nearest-edge picking through `SkillGraphGeometry`.
- `SkillNodeElement`: pooled node, progress ring by `Painter2D.Arc`, state classes `skill-node--open`, `--available`, `--silhouette`, `--island`, `--pruned`.
- `SkillGraphMenu`: context menu opened by a click on a node or an edge (build, restore, prune, with the cost and the reason a command is refused);
  `SkillGraphText`: effect and XP-source lines of the card.
- Node labels show the skill name; the corner block shows how many links can be added and the peak sum of the next edge point.
- `SkillGraphPalette`: pixel sizes and the `Painter2D` colours, a mirror of the graph tokens; no simulation constant is repeated there.
- Data: `SkillGraphQuery.Fill(ISkillGraphSource, SkillGraphSnapshot)` in `Assets/Scripts/EntitySystem/AI/Skills/`; the fog rule lives there, hidden vertices and edges are never written.
- Commands go through `ISkillGraphCommands`, implemented by `PlayerSkillGraph` (host: direct, client: `SkillGraphCommandServerRpc`).
- Refresh: a scheduled item every 250 ms compares `Revision`, `StateVersion` and a level checksum; closing the panel destroys it, so nothing runs while it is closed.
- Open: key `I` and a corner button (`SkillGraphLauncher`, created once by `Terminal.Setup`, DontDestroyOnLoad, the key is a runtime `InputAction`, not part of `InputAction.inputactions`),
  or the `~skills` command.
- The key and the button act only while the Gameplay map is active and a local player graph exists; opening disables all maps and enables UI, closing returns to Gameplay.
- `PanelSettings` fallback carries an empty `ThemeStyleSheet`; controls are styled in the USS file (class `skill-button`).

## Body readings view

- Runtime UI Toolkit, assembly `UIInventory`, `Assets/Scripts/UI/Body/`; style `Assets/Resources/UI/BodyReasons.uss` over `Assets/Resources/UI/DesignTokens.uss` (tokens only).
- `BodyReasonsLauncher` (made by `Terminal.Setup`): a runtime `InputAction`, key `R` (`KeyBinding`; no other binding takes it); no button, no `Update`.
- `BodyReasonsPanel.ToggleLocal` opens only on the Gameplay map and switches maps like `SkillGraphPanel`; the panel is destroyed on close, so a closed panel runs nothing.
- Data: `PlayerEntity.TryRead(BodyReading)` fills the vitals and `CreatureReasons` rows of the local authoritative body;
  a remote owner, a dead or a loading body gives a `BodyReadStatus` and one notice line.
- `BodyReasonsView` is the pure part: fixed name tables, one format per quantity, `MaxText` cap, refusal tone only for unmet hunger and court rows,
  `CourtResultText` and `BirthText` decode server codes only. Tests: `Assets/Tests/EditMode/BodyReasonsViewTests.cs`.
- A label is rewritten only when its displayed key changed (`BodyReasonsView.Key`); refresh is a scheduled item every 250 ms; the panel sends no RPC.

## Control hints and ambient cue

- Runtime UI Toolkit, `Assets/Scripts/UI/Hints/`, style `Assets/Resources/UI/ControlHints.uss` over the tokens sheet; sort order 20, below the modal panels.
- `ControlHintsLauncher` (made by `Terminal.Setup`) owns `ControlHintsState`, the `F1` toggle, the event subscriptions and the panel; it binds when the local player registers.
- `KeyHints.All` is the single table: label, fallback key text, input map action name or the launcher that owns a hard-coded key; one `PlayerPrefs` key per action (`PlayerPrefsHintStore`).
- Keys of map rows are read from the binding display string of the Gameplay action; `R`, `I`, `C`, `H`, `B`, `T / Y`, right Ctrl, mouse aim are table constants.
- Done marks: `PlaceEvent`, `PickUpEvent`, `DepositResultEvent`, `PlaceBlueprintResultEvent`, `MarkResultEvent`, `CourtResultEvent`,
  `BodyReasonsPanel.Opened`, `SkillGraphPanel.Opened`, map action `performed` (move, jump, inventory) and right Ctrl polled in the 250 ms refresh.
- First `firstWindowSeconds` of a session: every hint not performed this session; after it only hints never performed in this install, dimmed.
- `ControlHintsView` (pure): tables, length caps `MaxKeys` and `MaxLabel`, `ControlHintsState.VisibleMask`. Tests: `ControlHintsViewTests`.
- `AmbientCue.Select(BodyReading, hurtBelow)` gives Hungry (hunger row not met), Cold (drain above 1, no warmth here), Hurt (health below `hurtBelow`) in that order.
- The cue reuses `BodyReading.Status` and the `CreatureReasons` rows; it hides at rest and is not part of the `F1` toggle. Tests: `AmbientCueTests`.
- The panel takes no pointer events (`pickingMode = Ignore`) and never switches input maps; text is rewritten only when the visible set changes.

## Dev block grant

- `SolidBlockTool` creates the prefab, material, icon, `InventoryItemInfo` and `ObjectInfo` (`buildGrid`) by `SerializedObject`; sizes in `BuildScale` and `levelHeight` steps; a rerun changes nothing.
- Sizes are in grid steps (cell = `MapGenerator.TerrainScale`, level = `levelHeight`): `Levels` = y, `additionalOccupiedCells` = the other x*z cells, box `collisionSteps` = size.
- A cell is `MapGenerator.TerrainScale` = 2 world units and a block step equals it, so blocks on neighbouring cells touch.
- `UIInventory.GrantDevBlocks` runs after the local inventory loads, only for the host or a single player, under `UNITY_EDITOR || DEVELOPMENT_BUILD`.
- It tops up every block size to `devBlockCount` (active hotbar slot first, other hotbar slots, then bag) and never exceeds it; no `PlayerItemLedger` credit, remote owners are untouched.
- Tests: `SolidBlockAssetTests`, `DevBlockGrantTests`, `SolidBlockPitTests`.
