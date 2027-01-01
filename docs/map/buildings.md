# Buildings
Root: `Assets/Scripts/EntitySystem/AI/Buildings/`. Assembly: `EntitySystem`; `BlueprintSource.cs` and `WorldEdits` are in `ObjectSystem`.
Flag: `SimulationRules.buildingsEnabled` (on; world setting `featureBuildings`, see `docs/map/ai-experiments.md`). Rules: `Assets/Scripts/EntitySystem/AI/Rules/SimulationRules.Buildings.cs`.
Tests: `BuildingGeneTests`, `BuildingPlanTests`, `BuildingSiteTests`, `BuildingShieldTests`, `StoneTests`, `RockAssetTests` in `Assets/Tests/EditMode/`.

Player-selected appearances and near construction meshes: `docs/map/construction-rendering.md`.

## Entry points
| Type | File | Role |
|---|---|---|
| `IBlueprintSource` | `Assets/Scripts/ObjectSystem/ObjectInfo/BlueprintSource.cs` | One source abstraction for `BlueprintInfo` and run-time plans |
| `BlueprintRules` | `Assets/Scripts/ObjectSystem/ObjectInfo/BlueprintSource.cs` | The one validator: `BlueprintReject`, tally, support |
| `BuildPlan` | `Assets/Scripts/ObjectSystem/ObjectInfo/BlueprintSource.cs` | Run-time plan of `BlueprintInfo.CellCap` cells; no allocation after construction |
| `BuildingDevelopment` | `Assets/Scripts/EntitySystem/AI/Buildings/BuildingDevelopment.cs` | Genes, terrain probe and `XorShift32` to a plan; pure; once per build |
| `MapBuildProbe` | `Assets/Scripts/EntitySystem/AI/Buildings/MapBuildProbe.cs` | Height and occupancy under the anchor; unloaded tiles read as unbuildable |
| `BuildSite` | `Assets/Scripts/EntitySystem/AI/Buildings/BuildSite.cs` | A plan, its anchor and the repair time of every cell |
| `BuildSiteBoard` | `Assets/Scripts/EntitySystem/AI/Buildings/BuildSiteBoard.cs` | Sites of a colony (`ColonyState.Sites`), at most `buildSitesPerColony` |
| `BuildingWorks` | `Assets/Scripts/EntitySystem/AI/Buildings/BuildingWorks.cs` | `TryStart`, `TrySelect`, `Work` (the one work step), `NoteTaken` |
| `BuildingUpkeep` | `Assets/Scripts/EntitySystem/AI/Buildings/BuildingUpkeep.cs` | Batch sweep from `EntityManager.Update` every `buildingSweepInterval` |
| `BuildingShield` | `Assets/Scripts/EntitySystem/AI/Buildings/BuildingShield.cs` | Warmth retained across enclosed footprints and storage protected from raids |
| `FounderBuildingTemplate` | `Assets/Scripts/EntitySystem/AI/Buildings/FounderBuildingTemplate.cs` | Gene means and a spread for the building genes of a colony's founders |
| `FounderBuildingTemplatesMenu` | `Assets/Scripts/Editor/FounderBuildingTemplatesMenu.cs` | `Tools/TheRavine/Setup/Initialize Buildings`: five templates, listed in `SimulationRules.asset` |
| `StoneWorks` | `Assets/Scripts/EntitySystem/AI/Buildings/StoneWorks.cs` | Sweep every `stoneSweepInterval`: `NestState.Stone` becomes `SolidBlock` beside the nest for `stoneBlockEnergy` each |
| `RocksMenu` | `Assets/Scripts/Editor/RocksMenu.cs` | `Tools/TheRavine/Setup/World Objects/Create Rocks`: RockMass and RockChunk blocks, outcrop presets, retires the loose rocks |
| `BuildCommand` | `Assets/Scripts/EntitySystem/AI/Entity/Commands/BuildCommand.cs` | Agent verb `EntityAction.Build` |
| `PlayerBuilding` | `Assets/Scripts/EntitySystem/Entities/Player/Components/PlayerBuilding.cs` | The player's request through the same selection and work step |

## Data flow
1. Ten genes (`GeneticParameters.IdxBuildRadius` to `IdxBuildMaterial`) form one linkage group; the material gene indexes `SimulationRules.BuildingMaterial`.
2. `BuildingDevelopment.Develop`: footprint from radius and elongation, walls on its ring with openings aimed by `buildingWindAngle`.
3. Roofs go over wall-supported tiles by roof share; levels are bottom-first; the cell cap and radius cap come from `BlueprintInfo` and the rules.
4. `BuildingWorks.TrySelect` takes the nearest site of the colony that needs a cell or a repair, or starts one from the body's genes when it holds material.
5. The first site is anchored at the nest centre; later ones where the body stands, at least `buildingSiteSpacing` from the others.
6. `BuildingWorks.Work` places the next missing cell through `WorldEdits.TryPlaceBlueprintCell`: one stock unit, `buildingEnergyPerCell` booked in `EnergyFlows.Build`.
7. With nothing missing it mends the stalest cell: energy only. A cell is stale after `buildingDecaySeconds * buildingRepairFraction`.
8. `BuildingUpkeep.Sweep` removes cells not repaired for `buildingDecaySeconds` (`WorldEdits.Remove`); a site with no standing cell is released.
9. Brain: `Build` (goal `Forage`) is reachable through plan `Harvest` when `PlanHint.BuildReady` holds; `InputVectorizer` has the slots `BuildNeed` and `HeldMaterial`.
10. Material: `ObjectSensor.IsMaterial` makes the items of `buildingMaterialIds` portable; held material is placed, never burnt (`EntityModel.HeldIsFuel` gates `PutCommand`).
11. Dismantling is the pick-up path (`TryTakeObject`, `PickUpRequestServerRpc`); both call `BuildingWorks.NoteTaken`.
12. A cell of another colony's site counts in `ColonyStats.CellsTaken` and marks `ColonyChannel.Danger` as a raid does.
13. `BuildingShield.Decay` keeps the strongest enclosure per heat bucket. `WarmthField` clears only touched indices. `NestRaid.Bite` uses the site over the nest.
14. `buildingWarmthShield` and `buildingRaidShield` set to 0 switch those two effects off; shelter stays the roof rule (`CreatureCore.Sheltered`).
15. Persistence: `PopulationSnapshot.Site` in the population checkpoint; placed cells persist with the chunks.

16. Founders: `SimulationRules.founderBuildingTemplates` (template, weight); `DrawFounderBuilding` picks one per colony at a fresh start (`EntityManager.FounderContext`).
    Its building genes are drawn around the template means; every other gene stays random. Reseed, restore and birth are unchanged, so selection moves the colony away from it.
    A new `PlayerBody` (`PlayerBodyGenes.NewBody`) draws a template by the same rule. An empty list leaves founders as random as before.

17. Stone: `ObjectInfo.StoneSize` marks a rock; `ObjectSensor.IsStone` makes rocks up to `stoneGatherMaxSize` portable (like fuel and material, level 0, whole; any placement kind).
    A held rock is neither fuel nor material (`EntityModel.HeldIsStone`); `PutCommand` at the nest turns it into `NestState.Stone` (`StoneBlocks(size)` = size^3 times `stoneBlocksPerVolume`).
    `StoneWorks.Sweep` places `stoneBlockId` objects on a spiral around the nest and takes `stoneBlockEnergy` from `NestState.Storage` for each; stock is not saved.
    The shipped stone is `RockChunk` (1x1x1 block, `StoneSize` 1, half a block each): the `Chip` tiles of the outcrops; `RockMass` is not gathered.

## Invariants

- `ColonyApproximator.UpdateRange` counts only elapsed time out of range and carries fractional building work across updates. It refreshes repair times once on return.
- `ColonyDevelopment.MaterializeSites` places standing cells in loaded chunks. Missing chunks defer placement until the loaded set changes.
- `BuildSite.TryNextMissing` resumes at the first gap. Removing a cell moves the search back if needed.
- The player is a body like the others: same development from `PlayerBody.Genes`, same `BuildingWorks.Work`, same energy flow.
- The player request is intent only: `PlayerController.BuildRequestServerRpc`, row in `docs/SECURITY.md` section 14.
- No configuration keeps a building free: a worn cell is mended or lost.
- Sweep, development and the work step allocate nothing; arrays are taken at construction.
