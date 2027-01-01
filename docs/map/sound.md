# Sound

Root: `Assets/Scripts/SFX/`. Assembly: `Audio`; the producers of world sounds are in `EntitySystem` and `UIInventory`. Entry point and settings: `docs/map/core.md`.

## Voices and intake

- Folders under `Assets/Scripts/SFX/`: `Audio`, `UISounds`, `AmbientSounds`, `RadioSounds`, `MusicSoudns`, `SFXSounds`.
- `AudioService` muffles world SFX by `AmbientSystem.ComputeSubmersion` (`muffleStartDepth` to `fullMuffleDepth`). Footsteps in shallow water use `Water`, deeper ones sand.
- Submersion checks `WorldAudioListener.HeadOffset`, bound from `PlayerController.HeadOffset` (fallback: `AmbientSystem.earHeight`).
- `AudioService` owns sources, mixer routing and `AudioHandle` leases (a stale handle is inert). Every play goes through `VoiceBudget`.
- `VoiceBudget` (`Assets/Scripts/SFX/Audio/VoiceBudget.cs`): one allocator for categories Ui, Music, Speech, World, Cluster, Ambience. Rules: `VoiceBudgetSettings`.
- Capacity is the real-voice setting minus headroom. A rule has Reserved, Max, CriticalSlots and BaseScore; score 0..1 maps to `AudioSource.priority` by `ToUnityPriority`.
- Protection None, Protected, Critical: an equal-protection voice is displaced only by a higher score plus `replaceMargin`. A music crossfade counts both tracks.
- A speech utterance is admitted as one group (`TryAcquire` with count); a rejected group evicts nothing. `ReleaseGroup` cancels all its scheduled tokens.
- `SpeechAudioPlayer` releases a group when a protected cue displaces it. The world SFX pool is prewarmed (`VoiceBudgetSettings.prewarm`).
- Semantic path: `WorldSoundDirector.Submit(SoundRequest)` from any producer, one `Drain` in `LateUpdate`, listener `WorldAudioListener` at the local body.
- `SoundRequestQueue`: ordinary ring drops new on overflow (diverted to `FootstepClusterField`), critical ring keeps the newest. Reject beyond max hearing radius first.
- `Drain` order: cue radius, `SoundCueTable.Find` (surface falls back to Unknown), `SoundDedupe` by family, `Position2Int.Pack` cell and level, `SoundTopK`, budget.
- `SoundCueProfile.NearDistance`: loud cues keep their loudness up to it and fade evenly to the radius; zero is the logarithmic fall from one metre.
- The dedupe cooldown is marked only after the voice started. Variant choice runs after dedupe. Data: `SoundCueEntry`, `SoundCueProfile` in `SFXLibrary`.
- `PlayerController` binds the listener (`BindWorldAudio`), calls `NotifyAudioRelocated` on teleport and succession; `Bootstrap` calls `ReleaseWorld` on teardown.
- Tests: `VoiceBudgetTests`, `SoundIntakeTests`. `AudioService` and `WorldSoundDirector` need a scene, so they are not EditMode-tested.
- Agent speech synthesis is not here: `docs/map/ai.md`, section Speech.

## Ambience

- `AmbientSystem`: `Assets/Scripts/SFX/AmbientSounds/AmbientSystem.cs`; wind, fire, tornado and wild wind (`VortexLoop`, wind fallback) via `ParametricAmbience`, `AmbienceGate`, `IAmbientEnvironment`.
- `AmbienceLoop` with `AmbienceLoopVoice` (`Assets/Scripts/SFX/AmbientSounds/AmbienceLoop.cs`): stream, rain, blaze, foliage, crickets. Radius 0 is a loop without a place.
- `LoopVoice` (`Assets/Scripts/SFX/AmbientSounds/LoopVoice.cs`): the voice of any ambient loop; refused or displaced, it asks the budget again after a second. Order: `AmbienceScore`.
- In a flock only the first cry and the first wings are protected; the further voices take free places.
- `WorldAmbienceProbe` feeds them: rings of `TryGetWaterSurface`, `FireEvent.BlazeAround`, `RainAt`, climate humidity and wind, `DayConstants` with season and ground.
- `RockfallSettings`: rare rockfall from a steep slope near the listener, more often in rain; a sound only, nothing falls on the map.
- `WorldAmbienceProbe` uses local weather and wind. On high ground the wind loop follows wind speed, and lower down it follows gusts above the recent wind average.
- `WorldAmbienceProbe` combines `WindField` and weather gusts and locates active fires. `EntityManager` binds it even on clients without local weather simulation.
- Bird calls use protected voices and linear attenuation. The next interval includes the duration of the entire call.
- `ThunderPlayback` queues presented lightning on DSP time, selects a crack for near strikes, and attenuates the sound at arrival using listener distance.
- `NestDebugView` brightens the relocated nest's ring and plays the spatial sting from `AmbientLibrary` when the listener is in range.

## Music, radio, braams

- `MusicSystem` (`Assets/Scripts/SFX/MusicSoudns/MusicSystem.cs`) plays all three through the Music group. `MusicVoice` is one track with its fades; under a braam the rest steps back.
- Calm: a `Wellbeing` track of `MusicLibrary` while the local body is well, with a silence between tracks. `WellbeingRule` judges food and health, `WellbeingPresenter` asks it once a second.
- Braam: `UIInventory.OnDeed` calls `PlayDeed` for a deed of the Chronicle, `GreatDeed` for those of `ChronicleView.IsGreat`. A braam that sounds is not cut by a smaller one.
- Radio: `RadioPlayer` plays the nearest standing object with `ObjectInfo.IsRadio` in 3D (`WorldAmbienceProbe.TryFindRadio` by `StandingObjects`, twice a second); calm music is silent meanwhile.
- `RadioProgramme` finds the song and its place by `SimulationClock`, so the station goes on unheard. `RadioLibrary.MoodOf`: rain sad, day funny, night normal; static between songs.
- Switches and loudness: `UiElement.MusicSound`, `RadioSound`, `BraamSound` in the window View; over them the music volume of the settings.
- `RadioMenu` (`Assets/Scripts/Editor/RadioMenu.cs`, `RadioMeshBuilder.cs`): `Tools/TheRavine/Setup/World Objects/Create Radio` writes the thing and recipe 5. Who has hands makes it and puts it down.
- Tests: `MusicTests`; the recipe in `CraftDataTests`.

## Who submits

- `RippleStampSystem.OnSplash` submits a positional `WaterRipple` cue through the world sound intake; `RippleTrigger` gates splash audio with `ShoreGain` and a separate cooldown.
- `WorldContactAudio` submits player and agent contacts: built support, water, snow and rock by the rules of the terrain shader, mud by wetness, soil compaction.
- `WorldContactAudio.SubmitAct`: `Eat`, `Breath`, `Break`, `Build`, the same for creatures (commands) and the player (result RPCs). `MaterialOf` tells stone from wood.
- `WorldContactAudio.HarmCue` picks the cue of a remote owner's lost health; on a host `PlayerEntity.TakeHarmSounded` stops the repeat.
- `UIInventory` submits gather, break and place cues.
- Owner contact audio uses `StrideCycle`: walked distance and a minimum step interval, then peak-to-contact height for the landing gain.
- `BoidsBehaviour` calls `AmbientSystem.PlayTakeOff` when birds leave and `PlayBirdAlarm` when they were scared.
- `EntityModel.SubmitDamageCue` emits `Damage`, `Burn`, `WindHit`, `LightningHit` (`AttackCommand`: `Attack`).

## Clips

- `SoundBindingSetup` (`Assets/Scripts/Editor/SoundBindingSetup.cs`) binds `SFXLibrary`, `AmbientLibrary` (with `AmbientType.Cave`) and merges `UISoundLibrary`.
  Runs on Play once per `Revision` and via `Tools/TheRavine/Setup/Audio/Bind sounds`; tuned volumes stay.
- `UISoundSystem`: `Open`/`Close` on `WindowPanel`/`Terminal`, `Notification` on `GuidePanel`, `AgeMilestonePresenter`, `ColonyCuePresenter`.
  `Success` on learned `GuideState` topics and slot free games; `Coin`/`Reward` on slot and market outcomes.
- `MusicBindingSetup` (`Assets/Scripts/Editor/MusicBindingSetup.cs`) runs with it: `Music/Special` is calm, `SFX/Braaams` braams, `Music/Radio/<mood>` songs, `Music/Radio/Static` static.
  A new file in one of these folders is bound by the menu; tuned volumes stay.
- Imported cue and loop sources are listed in [audio credits](../audio-credits.txt).
