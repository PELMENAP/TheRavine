# Weather: storm cells, wind, tornadoes, fog
Root: `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Weather/`. Assembly: `ObjectSystem`. Namespace: `TheRavine.Generator`. The other map events: [map-events.md](map-events.md).
Tests: `Assets/Tests/EditMode/WeatherMathTests.cs`, `Assets/Tests/EditMode/WeatherFieldJobTests.cs`, `Assets/Tests/EditMode/AirFieldTests.cs`,
`Assets/Tests/EditMode/CloudMotionTests.cs`, `Assets/Tests/EditMode/CloudMeshTests.cs`, `Assets/Tests/EditMode/CloudFieldTests.cs`.

## Entry points

| Type | File | Role |
|---|---|---|
| `WeatherEvent` | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Weather/WeatherEvent.cs` | Storm cells, weather map, air field; parts `WeatherEvent.Lightning.cs`, `WeatherEvent.Tornado.cs` |
| `AirField` | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Weather/AirField.cs` | Wind, spin, humidity and fog of every chunk of the window; `AirFieldJob` |
| `AirMath` | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Weather/AirMath.cs` | Pure formulas of the air: prevailing wind, spin, saturation, fog, vortex; `AirGrid` |
| `WindField` | `Assets/Scripts/ObjectSystem/Wind/WindField.cs` | Base wind of the scene; `WindSampler`; `WindField.Read` is the one wind |
| `TornadoView` | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Weather/TornadoView.cs` | Funnels and dust |
| `WeatherFieldJob` | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Weather/WeatherFieldJob.cs` | Burst job: one texel of the weather map per index: rain, cover, charge, wetness |
| `WeatherRules` | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Weather/WeatherRules.cs` | `MapEventRules.weather`: cells, ground, air, tornadoes, humidity and fog, lightning |
| `WeatherMath` | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Weather/WeatherMath.cs` | Pure formulas: falloff, envelope, heat, spawn rate, ground rain, wetness, strikes |
| `WeatherView` | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Weather/WeatherView.cs` | Map texture, rain, cirrus, motion, `SkyCover`; settings `WeatherViewSettings` in `MapGenerator.weatherView` |
| `CloudMeshBuilder` | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Weather/CloudMeshBuilder.cs` | Cloud archetype surfaces and `CloudMeshes`, three LODs, built once |
| `CloudField` | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Weather/CloudField.cs` | Which clouds exist, by distance and LOD; drawn by `CloudFieldView.cs` |
| `LightningView` | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Weather/LightningView.cs` | Bolts, `_LightningFlash`, one point light; settings `WeatherViewSettings.lightning` |
| `SkyCover` | `Assets/Scripts/Core/SkyCover.cs` | Static cloud cover and rain over the camera; written by `WeatherView`, read by `DayCycle` and `FogCycle` |

## Storm cells and the map

1. `WeatherEvent` keeps up to `maxCells` storm cells as SoA `NativeArray`s, dense with swap-back. State lives on the authority only.
2. Every `stepInterval` of `SimulationClock`: cells age and move by `CloudMotion`; dead or outside cells leave. Its velocity is `WindField` mean × `driftFactor`
   × day scale (`WorldDayPhase.Rate` over that of a 600 s day, else 1), relaxed over `inertiaSeconds`; its integral is the cloud offset in double.
3. Then spawn, the air field, strikes and `WeatherFieldJob`, in that order. A cell also drifts aside with the local wind (`CellSteer`, `cloudSteer`).
4. A new cell takes the most humid of `cloudCandidates` places, may fail in dry air, and dries the air under it (`cloudUptake`).
   Spawn rate per hour (`WeatherMath.SpawnRate`) = convective part (follows `Heat` of the `DayCycle` phase, zero in winter) plus stratiform part (not tied to the phase).
5. Moisture and charge are drawn independently. Charge scales with `ChargeGrowth(heat)`; together they determine storm type.
   `rainCloudSize` multiplies natural cell radius, including its cloud, rain, shaft and gust footprint.
   `stormCloudScale` and `stormCloudHeight` change only the drawn storm cloud.
6. The weather map: `side * side` texels of `texelSize`, world-anchored and toroidal around `MapGenerator.WindowCenter`. A slot stores its world key and resets wetness when the key changes.
7. Map A: rain at the ground, cloud cover, charge, wetness. Wind, pressure, humidity and fog live in the air field.
8. `GroundRain` is moisture minus evaporation by heat and dryness: a hot dry cell rains into the air (virga).
9. Wetness is the only accumulated channel (`WetnessStep`: grows with rain, dries faster with heat and wind).
10. Reads are O(1) bilinear: `RainAt`, `WetnessAt`, `WindAt`, `ChargeAt`, `CloudCoverAt`; from the air field `WindAt`, `PressureAt`, `HumidityAt`, `FogAt`.
11. Debug: `MapGenerator` context menu `Spawn Rain Near Viewer`, `Spawn Thunderstorm Near Viewer`, `Spawn Dry Thunderstorm Near Viewer` (authority only, `debugWeatherRadius`).

## The air field

One node per chunk, `airSide`² nodes around the window centre, one Burst job per weather step; the cost does not depend on the number of loaded chunks.

1. Clouds set the divergence of the wind. Cover above the mean of the window spreads air (`cloudOutflow`), a growing charged cell draws it in (`cloudInflow`, `AirMath.Updraft`).
   The sum over the window is zero and the outflow is scaled by the share of clear sky: a uniform overcast makes no gust.
2. Two Poisson equations are solved for the whole window at once (red-black over-relaxation, warm start): the flow is the gradient of one potential plus the swirl of the other.
   So neighbouring winds always fit, and air can gather only where a cloud lifts it. The wind of a cloud points away from it and is strongest at its edge.
3. Spin grows where air gathers and decays elsewhere (`AirMath.SpinStep`): an updraft becomes a small cyclone.
4. The flow relaxes to the solution over `flowSeconds` and travels with the clouds between steps.
5. Humidity nears a value from lowland, water and wet ground, and drifts with the wind near the ground. `SurveyLowland` samples the terrain, a few chunks per step.
6. Fog grows where humidity exceeds what the cooled air holds (`AirMath.Saturation`, `Chill` by the `DayCycle` phase). Clouds hold the cooling back,
   wind above `fogCalm` blows fog away, warmth and dry air dissolve it.
7. Rates of humidity and fog run with the length of the day (`WeatherMath.CloudDayScale`).

## One wind

- `WindField.Read(field, weather, time, fallback)` is the only way to the wind: prevailing wind, its slow turn (`AirMath.Prevail`), local flow, tornadoes, ripples of the wind map.
- Readers: birds, leaves, fire and its smoke, wild winds, rain, wind sound. Storm cells and fair clouds (`CloudBend`) read the flow; grass gets the gust at the camera (`_WeatherWind.zw`).
- `BoidsBehaviour` copies the flow each frame, because its jobs may run during a weather step.
- Mtree trees sway by the scene `WindZone`: `WeatherView` turns it by the wind at the camera (`WindField.Sway`, up to `treeWindMax`). The authored wind is read once in `Awake`.
- `WindSampler.Flow` is the wind without the ripples, `Local` only the part the weather adds.

## Tornadoes

1. A tornado may appear where lift ≥ `tornadoLift` and spin ≥ `tornadoSpin` (`AirField.Tracks`), up to `maxTornadoes`; it follows that place and fades when the swirl does.
2. In the core `TornadoDamageAt` harms every creature, the player included (`DeathCause.Wind`), once per weather step along the path of the vortex. It destroys no objects and moves no bodies.
3. Agents within `tornadoSenseRadius` get `ReportHazard` (`EntityManager.ApplyTornado`).
4. `TornadoView` draws the funnel with `Assets/Resources/Weather/Tornado.shader`; `~weather tornado` requests one.

## Lightning

1. Per step each cell fires `StrikeRate(charge * envelope)` strikes.
2. A strike takes `candidateSamples` random cells within `strikeRadius` and picks the tallest burnable object by `FireEvent.SizeOf`; no object means the ground.
3. A strike on a burnable object calls `FireEvent.TryIgnite` with chance `ignitionPerStrike * (1 - WetnessAt)`.
4. Below `groundThreshold` a cell only flashes in the cloud (no ground point).
5. All flashes go into a fixed ring (`StrikeCount`, `StrikeAt`); `Ground` marks the ones with a ground point.
6. `LightningDamageAt(p)` and `TryFindNearestStrike` read the ground strikes of the last step; the cause is `DeathCause.Lightning`.
7. Agents: `EntityManager.ApplyLightning` once per weather step after `ApplyWildWind`: `ReportHazard` within `fireSenseRadius` of a strike, then `LightningDamageAt`.
8. Players: `PlayerEntity.LightningDamage` in the metabolism next to `WindDamage`: the same function, the same `StepIndex`-seen pattern.
9. `LightningView` publishes each consumed strike once. `EntityManager` forwards it to `AmbientSystem` for thunder delayed by distance to the listener.

## Weather rendering

- `WeatherView` uploads the map to the `RGBAHalf` `_WeatherMap` only when `WeatherEvent.Version` changes; shader side `Assets/Shaders/Effects/WeatherCommon.hlsl`.
- Between steps it shifts storm clouds, shafts and map samples by velocity × (now − `StepTime`) (`_WeatherShift.xy`; `zw` drives gusts on water). A replica integrates its own `CloudMotion`.
- `Assets/Resources/Weather/Rain.shader`: mesh-less drops in a box around the camera, kept by the local rain. The `RAIN_SHAFT` variant draws a leaning column of
  rain per storm cell in slices along the ray, from inside the cloud base down. A slice writes its own depth, so the depth test hides it; no depth texture is read.
  Unloaded cells use the ravine elevation. An empty Shaft material field uses Rain; the Editor refreshes copies in Play Mode.
- Lower layers and storm cells are meshes (`Assets/Resources/Weather/CloudMesh.shader`, `Assets/Shaders/Effects/CloudMesh.hlsl`). `CloudMeshBuilder` deforms
  icospheres to a smooth union of spheres above a flat base: 3 fair, 2 wisp, 2 storm archetypes; 1280, 320, 80 triangles.
- `CloudField`: fair clouds on a hashed grid per layer in airspace (world minus cloud offset) keep place, size, turn and archetype; layer thickness caps height.
  A storm cell is three instances from the cell, not the map; fair clouds in its footprint shrink. Rebuilt on a `RebuildCell` crossing, step or rule change.
- The shader shrinks clouds at the field edge (larger of `cloudExtent` and 2.5 × `cirrusCloudPlaneY`) and culls them against the frustum.
- One indexed draw per layer and LOD (`CloudField.GroupCount`), back to front, queues Transparent−7 to −2. `ZWrite On` inside a slice behind all `RavineBackdrop`
  depth; the instance index is its rank and owns a part of the slice, so clouds never cut into each other. Colours and gains: `WeatherViewSettings.cloudMaterial`.
- Cirrus (`CloudLayer.shader`, queue Transparent−8, far depth): soft patches of fibres along `CloudField.CirrusAxis`; `CloudNoise`, `CloudDensity.hlsl`.
- `CloudShadowMap` draws footprints of the lowest and storm clouds from above into an anchored `R8` texture every `cloudShadowInterval`, densest value kept.
  Terrain and grass project the same sun direction (`cloudShadow`, `cloudShadowContrast`); the weather map is the fallback outside the baked footprint.
- `LightningView` builds bolts on the CPU for `Assets/Resources/Weather/Lightning.shader`; `_LightningFlash` lights rain, clouds and `Skybox.shader`.
- `WeatherView` writes `SkyCover`; `DayCycle.ApplyVisuals` dims the sun, `FogCycle.Apply` thickens the fog in rain.
- Fog of the chunks goes to the shader as `_FogMap` (`VolumetricFog.shader`, one sample per ray step); `FogCycle` sets only the greatest density and the height.
  Without simulated weather (`SkyCover.HasFog` off) `FogCycle` keeps its day curves and random nights.
- A cloud instance carries its own velocity (`CloudInstance.Motion`); the bend of fair clouds is drawn one step late, so nothing jumps at a step.

## Invariants

- Weather state is authority-only. `PlayerController.Weather.cs` sends a remote owner the tornadoes each weather step and the clock of the prevailing wind
  (`WeatherEvent.Mirror`); a replica has no storm cells, local wind or fog map.
- The air field is a function of the storm cells, the terrain and its own last step.
- The player and agents take the same `LightningDamageAt` and `TornadoDamageAt`; nothing in either tells a player from an agent.
- The simulation never reads `SkyCover`; it reads the map through the `WeatherEvent` API.
- Weather state changes only in `WeatherEvent.Step`; `Spawn` is the only entry for a new cell; `Disperse`, `RequestStrike`, `RequestTornado` (`~weather`) act in the next step.
- No consumer adds `WindAt` to a sampler: `WindField.Read` already holds it.
