# Inventory, craft, items, UI

Root: `Assets/Scripts/Model/InventoryModel/`, `Assets/Scripts/UI/`, `Assets/Scripts/ScriptableData/Item/`.
Assemblies: `Inventory`, `UIInventory`, `Info`. Tests: `Assets/Tests/EditMode/PlayerItemLedgerTests.cs`, `ItemQualityTests.cs`. Craft: `docs/map/craft.md`.

## Entry points

| Type | File | Role |
|---|---|---|
| `InventoryModel` | `Assets/Scripts/Model/InventoryModel/InventoryModel.cs` | Pure model: slots, stacks |
| `EventDrivenInventoryProxy` | `Assets/Scripts/Model/InventoryModel/EventDrivenInventoryProxy.cs` | Wrapper that raises added / removed / changed events |
| `UIInventory` | `Assets/Scripts/UI/Inventory/UIInventory.cs` | `ISetAble` service. Binds inventory after the owner profile. Starter slots stay pending through failed checkpoints |
| `HudMessage`, `HudText` | `Assets/Scripts/UI/Inventory/HudMessage.cs`, `HudText.cs` | Urgent message above the hotbar and its English string table; each line also enters `EventJournal` |
| `ColdHintPresenter`, `ColdHintRule` | `Assets/Scripts/UI/Inventory/ColdHintPresenter.cs`, `ColdHintRule.cs` | One cold-night hint per session from state: night, outside a nest, drain above 1 |
| `DamageFlash` | `Assets/Scripts/UI/Inventory/DamageFlash.cs` | Short flat tint on owner damage |
| `InventoryMirror` | `Assets/Scripts/UI/Inventory/InventoryMirror.cs` | Prefers selected food and craft cells. `SpendReservation` holds stock for requests in flight |
| `DevBlockGrant` | `Assets/Scripts/UI/Inventory/DevBlockGrant.cs` | Editor and development builds only: pure helper to top up `SolidBlock` items (no longer granted automatically on load) |
| `SolidBlockTool` | `Assets/Scripts/Editor/SolidBlockTool.cs` | Menu Tools/TheRavine/Development/Create Test Block: placeable `SolidBlock`, `SolidBlock2x1x1`, `SolidBlock2x2x2` |
| `EmberTool` | `Assets/Scripts/Editor/EmberTool.cs` | Menu Tools/TheRavine/Development/Create Ember: unplaceable item `Ember` whose `ObjectInfo` has `emitsWhenHeld` (held in the active hotbar cell) |
| `BranchMenu` | `Assets/Scripts/Editor/BranchMenu.cs` | Menu Tools/TheRavine/Setup/World Objects/Create Branches: fuel item `Branch`, birch and spruce spawn profiles and death drops |
| `MeatItemMenu` | `Assets/Scripts/Editor/MeatItemMenu.cs` | Tools/TheRavine/Setup/World Objects/Create Meat Item: `Meat` wired to `Corpse.asset`, mesh, icon |
| `WorldEditFeedback` | `Assets/Scripts/UI/Inventory/WorldEditFeedback.cs` | Local human only: refusal marker with a short reason and `UISoundSystem.PlayDeny`; pick-up icon flight to the slot |
| `CraftService` | `Assets/Scripts/UI/CraftService.cs` | The craft cells as one attempt: mix, surroundings, progress bar, request, delivery of the product, readout |
| `CraftPresenter` | `Assets/Scripts/UI/CraftPresenter.cs` | Button and progress bar of the craft cells; tells when they come into view |
| `CraftPanel` | `Assets/Scripts/UI/Craft/CraftPanel.cs` | Mix axes below the ingredients, conditions and outcome alongside them. See `docs/map/craft.md` |
| `UIDragger` | `Assets/Scripts/UI/Inventory/UIDragger.cs` | Press to inspect, move past `dragThreshold` to drag, tap or right click for actions |
| `ItemDescriptionRegistry` | `Assets/Scripts/ScriptableData/Item/Description/ItemDescriptionRegistry.cs` | Per observer cache of procedural descriptions; falls back to `info.description` |
| `ItemDescriber` | `Assets/Scripts/ScriptableData/Item/Description/Lore/ItemDescriber.cs` | Composes up to three sentences from lore phrases by observer expertise, doubt and lens |
| `ItemLoreRepository` | `Assets/Scripts/ScriptableData/Item/Description/Lore/ItemLoreRepository.cs` | Loads, validates, merges and caches `ItemLore` and groups (LRU) through `IItemLoreSource` |
| `ItemLoreImporter` | `Assets/Scripts/Editor/ItemLoreImporter.cs` | Tools/TheRavine/Setup imports lore, Validation checks files and coverage |
| `InfoManager` | `Assets/Scripts/ScriptableData/Item/InfoManager.cs` | Access to item data assets |

## Data flow

1. The player's `EventBusComponent` raises place and pick-up events; `UIInventory` updates the model through the proxy.
2. `CraftService` sends the mix of the craft cells with `PlayerEntity.RequestCraft`, as host and as client; `CraftResultEvent` releases the reservation and changes the inventory.
3. Every result event of a spent unit names its quality (`ItemQuality`), so `InventoryMirror.Consume` removes the same unit as the server.
4. The server validates UI slot layouts against slot kinds, item limits and ledger totals before saving them.
   Old profiles without layouts initialize items in storage slots.
5. The server side of placement and pick-up is in `docs/map/player-net.md`.
6. A fuel deposit or a blueprint reserves its stock at send time (`IPlacementSource.TryReserveObjects`); the result event releases it.
   `UIInventory` consumes one unit on an Ok `DepositResultEvent`, and the units listed in `Spent` on `PlaceBlueprintResultEvent`.
7. From the item context menu (`UIItemContextMenu`), food goes to `PlayerController.RequestEat`, `EatResultEvent` echoes the source slot and quality for the owner.
   `Take apart` on a made thing goes to `PlayerController.RequestTakeApart`; `TakeApartResultEvent` consumes it and grants the parts.

## Item data

- Item types and slots: `InventoryItemInfo.cs`, `InventorySlot.cs`, `SlotKind.cs`, `InventoryItemState.cs` in the model folder.
- Item assets: `Assets/Scripts/ScriptableData/Item/ItemInfo/`. Classes: `Assets/Scripts/ScriptableData/Item/DataItems.cs`, `ItemClass.cs`.
- Description, title and icon live in the `InventoryItemInfo` asset; an item without own behaviour needs no class.
- `Assets/Scripts/Editor/ItemPipelineBuildCheck.cs` updates `Assets/Sprites/UI/InventoryIcons.spriteatlasv2` on editor load, after item imports and before client builds.
  `Assets/Scripts/Editor/ItemIconBaker.cs` renders readable static meshes into Assets/Sprites/UI/Items at 48 px. Assign a sprite outside the generated path to keep custom art.
  The atlas packs distinct `spriteIcon` and `infoSprite` references from `DataItems` with point filtering and no rotation. UI code keeps the original sprite references.
- `Assets/Scripts/Editor/ItemModelAssets.cs` provides coloured meshes under Assets/Meshes/Items and the shared `Assets/Material/Items/VertexColor.mat`. Surface channels are in [lighting](lighting.md).
  `Assets/Scripts/Editor/ItemBoxPostprocessor.cs` combines compatible boxes on import. The source boxes stay editable. Tests in `ItemModelAssetTests`.
- `InventoryTypeCache.Resolve` maps `InventoryItemInfo.id` to a class of that name, else to `DefaultItem` (`Assets/Scripts/ScriptableData/Item/DefaultItem.cs`).
- A class of its own is needed only for behaviour (`ItemClass.TryUse`); its name must equal the item id.
- Editor tools: `Assets/Scripts/Editor/ItemPipelineValidator.cs` (menu Tools/TheRavine/Validation, runs before play and build), `ItemWizardWindow.cs`.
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
- `UIInventory.slotKinds` sets profile indices. `UIInventory.View.cs` groups `UIInventorySlot` by kind and shows the last `pocketSlots` bag cells as pockets. Hotbar keys follow list order.
- Body readings, control hints, ambient cue and the body stack: `docs/map/body-ui.md`.
- Settings and world list: `Assets/Scripts/UI/Settings/` — `SettingsUI`, `SettingsCarousel`, `WorldManagerUI`, `WorldSettingsUI`, `WorldItemUI`.
- `PauseUI` owns the pause overlay. Escape dismisses `UIItemContextMenu`. Styles: `Assets/Resources/UI/Inventory.uss`, `Assets/Resources/UI/Menu.uss`.
- Console input focus: `Assets/Scripts/UI/Console/AlwaysFocusedInput.cs`; the console itself is `docs/map/terminal.md`.

## Invariants

- The inventory model has no Unity or UI dependency.
- Item identity is `InventoryItemInfo.id`, not the C# type: `HasItem`, `Remove` and saves compare ids; ids are never renamed after release.
- `InfoManager` keys `DataItems` by id; an asset missing from `DataItems` cannot be loaded from a save.
- Stacking compares item id and quality (`InventorySlot.Holds`).
- Lore files are untrusted input: validated on import and again on load, rendered with `<>{}` removed (`docs/SECURITY.md` sections 7 and 11).
- UI is not a hot path; clarity over speed (`docs/OPTIMIZATION.md` section 9).

## Hot paths

None.

## Skill graph view

- Runtime UI Toolkit (technology map: `docs/UI_STYLE.md` section 11): `Assets/Scripts/UI/SkillGraph/`, assembly `UIInventory`.
  Style: `Assets/Resources/UI/SkillGraph.uss` over the tokens of `Assets/Resources/UI/DesignTokens.uss`, loaded first; rules: `docs/UI_STYLE.md`.
- `SkillGraphPanel`: link/XP meters; hover only highlights, click selects, right-click or card button opens `SkillGraphMenu`. `Fit graph` overlays the canvas corner.
- `SkillGraphCanvas`: pan and zoom move the grid and rings with the root. `SkillGraphGeometry` fits visible bounds and picks edges with the same transform as the canvas.
- `SkillNodeElement`: pooled node, progress ring by `Painter2D.Arc`, state classes `skill-node--open`, `--available`, `--silhouette`, `--island`, `--pruned`.
- `SkillGraphMenu`: build/restore/prune menu (cost, refusal reason) via node right-click, card links button, or edge click. `SkillGraphText`: card text lines.
- `SkillNodeGlyphs` draws a vector icon and category ticks unless a sprite is registered. Names appear on hover, focus and in the card.
- `SkillGraphPalette`: pixel sizes and the `Painter2D` colours, a mirror of the graph tokens; no simulation constant is repeated there.
- Data: `SkillGraphQuery.Fill(ISkillGraphSource, SkillGraphSnapshot)` in `Assets/Scripts/EntitySystem/AI/Skills/`; the fog rule lives there, hidden vertices and edges are never written.
  Solid paths show active links, frontiers and bridges. Separate dashes mark potential, pruned and island links. `SkillEdgeKind.Frame` is a faint guide.
- Commands go through `ISkillGraphCommands`, implemented by `PlayerSkillGraph` (host: direct, client: `SkillGraphCommandServerRpc`).
- Refresh: a scheduled item every 250 ms compares `Revision`, `StateVersion` and a level checksum; closing the panel destroys it, so nothing runs while it is closed.
- Open: key `I` (`SkillGraphLauncher`, created once by `Terminal.Setup`, a runtime `InputAction`) or the tab of any window; on touch the button `Окна` opens the body window or `ViewPanel`,
  or the `~skills` command (`SkillGraphPanel.ToggleFromTerminal`), which opens it whatever map holds the input.
- A key acts while the Gameplay map is active or another window is open; opening disables all maps and enables UI, closing returns to Gameplay.
- The fallback `PanelSettings` of `UiStyle.CreateSettings` carries an empty `ThemeStyleSheet`; buttons are styled in `Assets/Resources/UI/Window.uss` (class `button`).

## Market panel

- `Assets/Scripts/UI/Market/`, sheet `Assets/Resources/UI/Market.uss`; data flow of the exchange: `docs/map/economy.md`.
- `MarketLauncher` (key `M`) toggles `MarketPanel`; top tab `Market` (`hints.market`) hosts `Exchange` (`hints.exchange`) and enabled deals tabs.
- Shows good list (`MarketPanel.ResolveGoodName`), `MarketChart`, scarcity, depth, order form, own lots. `MarketView` holds scaling, steps, span caption and texts.
- Away from a trading place the form is hidden, the cancel buttons are disabled and the reason is shown; a refusal shows `HudMessage` and `PlayDeny`.
- Closing sends `RequestMarketWatch(-1)` and destroys the panel; nothing runs while it is closed.
- Tests: `MarketViewTests`, `MarketViewDataTests`.

## Windows and the event log

- `WindowPanel` (`Assets/Scripts/UI/Windows/WindowPanel.cs`): base of every window: shell, tabs, note, close (also Esc), input maps, refresh.
- One window is open at a time; another key or a tab swaps it.
- `WindowTab.All` (`Assets/Scripts/UI/Windows/WindowTabs.cs`) lists the tabs; a window that does not exist in this world, or is switched off, has none.
- `UiElements`, `ViewPanel` (key `F2`): every window and indicator is switched on its own: `docs/map/view-ui.md`.
- `UiStyle` holds panel settings, sheets and fonts; shared sheet `Window.uss`.
- `EventJournal` (`Assets/Scripts/UI/Log/EventJournal.cs`): ring of 128 lines on simulation time, newest first; a repeat within 10 s counts up; cleared when the inventory starts.
- Quiet lines go only to the journal: a placed or mended cell, an accepted mark, entering a nest, age milestones but the last, damage, a filled or expired lot.
- `EventLogLauncher` (made by `Terminal.Setup`, key `L`) toggles `EventLogPanel`. Tests: `EventJournalTests`. The colony board: `docs/map/colony-ui.md`.
- `ChronicleLauncher` (made by `Terminal.Setup`, key `K`) toggles `ChroniclePanel`: `docs/map/player-needs.md`.

## Dev block grant

- `SolidBlockTool` creates the prefab, material, icon, `InventoryItemInfo` and `ObjectInfo` (`buildGrid`) by `SerializedObject`; sizes in `BuildScale` and `levelHeight` steps; a rerun changes nothing.
- Sizes are in grid steps (cell = `MapGenerator.TerrainScale`, level = `levelHeight`): `Levels` = y, `additionalOccupiedCells` = the other x*z cells, box `collisionSteps` = size.
- A cell is `MapGenerator.TerrainScale` = 2 world units and a block step equals it, so blocks on neighbouring cells touch.
- Automatic starter inventory and dev block granting on load are disabled; `DevBlockGrant` remains as a tested helper.
- Tests: `SolidBlockAssetTests`, `DevBlockGrantTests`, `SolidBlockPitTests`.
