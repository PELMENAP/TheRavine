# Map events: fire, wild winds, weather
Root: `Assets/Scripts/ObjectSystem/Map/GlobalEvents/`. Assembly: `ObjectSystem`. Namespace: `TheRavine.Generator`.
Tests: `Assets/Tests/EditMode/FireMathTests.cs`, `Assets/Tests/EditMode/WildWindMathTests.cs`.
Weather, wind, tornadoes, fog and their rendering: [weather.md](weather.md).

## Entry points

| Type | File | Role |
|---|---|---|
| `GlobalMapEvents` | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/GlobalMapEvents.cs` | Owns the map events; created, ticked and disposed by `MapGenerator` (`MapGenerator.Events`) |
| `IMapEvent` | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/IMapEvent.cs` | One event: `Step(now, dt)` on the authority, `Render(camera)` with a graphics device; also `IMapSeason` |
| `MapEventRules` | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/MapEventRules.cs` | Rules asset of all events (`fire`, `wildWind`, `weather`); `MapGenerator.mapEventRules`; defaults when unset |
| `FireEvent` | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Fire/FireEvent.cs` | Fire simulation; also a random-tick handler; `FireCell` per burning object |
| `FireMath` | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Fire/FireMath.cs` | Pure formulas: size, burn time, spread reach and attempts, heat |
| `FireView` | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Fire/FireView.cs` | Fire rendering and lights; settings `FireViewSettings` in `MapGenerator.fireView` |
| `WildWindEvent` | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Wind/WildWindEvent.cs` | Gusts in an altitude band on the ravine walls; `GlobalMapEvents.Wind`; Burst `WildWindStepJob` |
| `WildWindRules` | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Wind/WildWindRules.cs` | `MapEventRules.wildWind`: band, fade, step, gusts, radius, speed, drift, lost target, reports, damage |
| `WildWindMath` | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Wind/WildWindMath.cs` | Pure formulas: band, fade, falloff, gust damage, wall z, activity, pursuit step, wrap |
| `WildWindView` | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Wind/WildWindView.cs` | One GPU boid flock per gust near the camera; settings `WildWindViewSettings` in `MapGenerator.wildWindView` |
| `WeatherEvent` | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Weather/WeatherEvent.cs` | `GlobalMapEvents.Weather`, see [weather.md](weather.md) |
| `SeasonClockSource` | `Assets/Scripts/EntitySystem/AI/Colony/SeasonClockSource.cs` | `IMapSeason` over `SeasonClock`, incl. `WinterApproach`; set by `EntityManager` |

`MapGenerator.mapEventRules` is the rules asset; unset gives defaults and a warning.
## Data flow

1. `MapGenerator.SetUp` creates `GlobalMapEvents` after `RandomTickService`; it registers `FireEvent` as a tick handler.
2. `MapGenerator.Update` calls `GlobalMapEvents.Tick` after the random ticks: `Step` where `WorldAuthority.IsAuthority`, then `Render`.
   With a season source set, `Tick` also publishes the shader globals `_Season` and `_WinterTint` (`SeasonClock.WinterTint`, smooth both ways) once per second.
   The grass shader turns `_WinterTint` into a per-place tint: patch noise, soil fertility and blade hash set when each place yellows.
3. `GlobalMapEvents` adds `WeatherEvent` before `FireEvent`, so the fire step reads the weather of the same frame; no `WeatherEvent` when `rules.weather` is null.
3. An object burns only if `ObjectInfo.ObjectCanBurn`. Its fire size is the height of its baked collision shape, else `FireRules.defaultSize`, clamped.
4. A random tick on a burnable object ignites it with `ignitionChance` times the season factor times `1 - WetnessAt`; no fire in winter (`IMapSeason`).
   The code default of `ignitionChance` is 0: lightning is the cause of fire.
5. Every `stepInterval`: time left drops (slower under rain), a burnt-out object is removed through `WorldCommandBuffer`, the rest try to spread.
6. Spread: `SpreadAttempts(size)` random cells within `SpreadReach(size)` cells, chance falls with distance and follows the one wind (`WindField.Read`).
7. A cell of a multi-cell object resolves to its primary cell; the burning key is always the primary cell.
8. Heat: `HeatDamageAt(p)` is `damagePerSecond` scaled by cover inside `HeatRadius(size)`; `HeatBounds` bounds all heat.
9. Agents take heat once per fire step (`EntityManager.ApplyFireHeat`, `StepIndex`, `LastStep`); players in `PlayerEntity` metabolism.
   Fire and wild wind scan live motion rows in manager order. The perception grid holds the start-of-window snapshot. Heat queries use the burning-cell list when smaller than their search square.
   In the same pass `FindNearestBurning` (`TryFindNearestBurning`) gives an agent within `fireSenseRadius` cells the nearest burning cell,
   and `EntityModel.ReportHazard` turns it into a threat source before any damage.
10. `FireEvent` keeps the burning keys in a dense list in step with the hash (`FireCell.Slot`, swap-back);
    `TryFindNearestBurning` scans it when it holds fewer than (2R+1)² cells, else the square (`FindNearestBurningDense` and `FindNearestBurning` agree, ties included).
11. `FireView` tracks changes to `FireEvent.Version` and residue, uploading the latest buffer on visible frames. Lights update independently. Wind flocks test padded bounds before dispatch.
12. `SnapshotSubscriptions` subscribes loaded chunks with load tokens and `FireSnapshotStream` sends revisioned snapshots; empty snapshots clear a chunk and stale data is ignored.

## Wild winds

1. Created by `GlobalMapEvents` after `FireEvent` (`GlobalMapEvents.Add`); not created when `ravineWallHeight` is 0. State lives on the authority only.
2. `Active`: the simulated square reaches the wall (`WildWindMath.Reaches`: window centre `|z|` plus `(NalReach + 0.5) * chunkSize` ≥ `halfWidth`); callers check it first.
3. On activation the gusts are evenly spaced along both walls at different heights, with valley-side clearance. Patrol slots drift and wrap along x.
4. A creature in the band calls `ReportCreature(position)` into a fixed buffer of `reportCapacity`; an overflowing report is dropped.
5. Every `stepInterval`: a gust can pursue a report on its wall within its patrol slot's local radius.
   It returns to the moving slot when the report leaves that radius or expires. The report buffer is cleared after the step.
6. `DamageAt(position)`: zero outside the band; inside, the sum over gusts of `damagePerSecond * Falloff(distance, gustRadius) * BandFade`.
7. Agents: `EntityManager.ApplyWildWind` once per wind step after `ApplyFireHeat`: report, then `DamageAt * LastStep` with `DeathCause.Wind`.
   Players: `PlayerEntity.WindDamage` in the metabolism next to `BurnDamage`: report once per wind step, then `DamageAt * dt` with `DeathCause.Wind`.
8. `WildWindView` reuses `Assets/Shaders/Boids/BoidsStep.compute` and `Assets/Shaders/Boids/BoidsRender.shader` through `BoidFlockGpu`, centred on the gust (`_Center`), time `SimulationClock`.
   `flockConcentration` scales cohesion and centre attraction of the visual flock.

## Fire under rain

- `FireCell.Wet` grows by `RainAt * step`; the fire goes out (the object stays) when `Wet >= FireMath.QuenchNeed(size)`.
- A small fire needs less than a step of heavy rain; the largest need a long strong rain. Burn time stretches under rain (`FireMath.BurnRate`).
- Spread chance is multiplied by `FireMath.RainDamp(rain at the source, wetness at the target)`; a target above `wetIgnitionLimit` does not ignite.
- Spread direction is `WindSampler.Sample`, the same wind as for birds and leaves: a storm pushes fire away from itself, a tornado turns it.

## Rendering

- Shaders: `Assets/Resources/Fire/FireSmoke.shader` (scorch, up to 5 puffs), `Assets/Resources/Fire/FireFlame.shader` (glow, up to 6 tongues, up to 10 embers).
- Shared code: `Assets/Shaders/Effects/FireCommon.hlsl`. Instance: position and seed, life, terrain normal, size and total burn time.
- Tongue, ember and puff counts and all sizes grow with the fire size; tall objects get tongues and embers along their height.
- Materials are created from the shaders at runtime unless `FireViewSettings.flameMaterial` / `smokeMaterial` are set; the look is in material properties.
- Up to `FireViewSettings.lights` shadowless point lights on the heaviest fire clusters near the camera.
- The shaders extrapolate time left from `FireEvent.StepTime`, so a fire fades out without a pop. Time is `SimulationClock`: a pause freezes the fire.

## Testing

- `MapGenerator` context menu `Ignite Fire Near Viewer`: ignites up to five burnable objects within `debugIgniteRadius` cells (authority only).
- Plant food `ObjectInfo` assets have `ObjectCanBurn` on; meat (`Corpse`) and non-food assets have it off.

## Invariants

- Fire simulation remains authoritative; remote clients render revisioned, whole-chunk fire snapshots. Weather state remains authority-only.
- Every world change made by fire goes through `WorldCommandBuffer`.
- A new event implements `IMapEvent`, is added through `GlobalMapEvents.Add`, keeps its rules in `MapEventRules`, and disposes its native memory.
- The player and agents take the same `HeatDamageAt`. The player and agents take the same `DamageAt` and report through the same `ReportCreature`; nothing in either tells a player from an agent.

## Hot paths

`docs/map/HOT_PATHS.md`, section World.
