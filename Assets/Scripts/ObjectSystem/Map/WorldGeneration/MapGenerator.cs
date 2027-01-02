using System.Threading;
using Cysharp.Threading.Tasks;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

using TheRavine.Extensions;
using TheRavine.Base;
using TheRavine.ObjectControl;
using TheRavine.EntityControl;
using TheRavine.ViewControl;

#if UNITY_EDITOR
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("EntitySystem.Tests.EditMode")]
#endif

namespace TheRavine.Generator
{
    using EndlessGenerators;
    using Unity.Mathematics;

    public enum WeatherKind : byte { Rain, Thunderstorm, DryThunderstorm }

    public partial class MapGenerator : MonoBehaviour, ISetAble, IWorldCommandTarget
    {
        [SerializeField] private ChunkGenerationSettings chunkGenerationSettings;
        [SerializeField] private ChunkGenerationSettings plateauSettings;
        private ChunkGenerationSettings activeSettings;

        public const int TerrainSide = 64, chunkScale = 1, TerrainScale = 2;
        public const int chunkSize = TerrainScale * TerrainSide;
        public const int generationSize = TerrainScale * TerrainSide * (1 + 2 * chunkScale);
        public const float maxTerrainHeight = 100f;

        public const int TerrainShift = 1;
        public const int TerrainRowShift = 6;
        public const int ChunkShift = TerrainShift + TerrainRowShift;
        public const int TerrainRowMask = TerrainSide - 1;
        public const int WindowSide = 2 * chunkScale + 1;
        public const float InvTerrainScale = 1f / TerrainScale;
        public const float InvChunkSize = 1f / chunkSize;
        // The viewer may sit up to half a chunk off the centre of the central water block;
        // a window wider than this would leave the block.
        public const float RippleWindowLimit = (WindowSide - 1) * chunkSize;

        public const int BuildScale = 1;
        public const int BuildSub = TerrainScale / BuildScale;
        public const int BuildSide = TerrainSide * BuildSub;
        public const int BuildShift = 0;
        public const int BuildSubShift = 1;
        public const int BuildRowShift = TerrainRowShift + BuildSubShift;
        public const int BuildRowMask = BuildSide - 1;
        public const int BuildCells = BuildSide * BuildSide;
        public const int BuildPerTerrain = BuildSub * BuildSub;
        public const float InvBuildScale = 1f / BuildScale;

        private const int ShiftCheck = 1 / ((1 << TerrainShift) == TerrainScale && (1 << TerrainRowShift) == TerrainSide && (1 << ChunkShift) == chunkSize ? 1 : 0);
        private const int BuildShiftCheck = 1 / ((1 << BuildShift) == BuildScale && (1 << BuildSubShift) == BuildSub && (1 << BuildRowShift) == BuildSide && BuildScale * BuildSide == chunkSize && BuildSub * BuildScale == TerrainScale ? 1 : 0);

#if UNITY_EDITOR
        private FarObjectRenderer CaptureForest => endless != null && endless.Length > 3 ? endless[3] as FarObjectRenderer : null;
        public bool CaptureWorldAlive => ready && !disposed && hasWindow;
        public string OriginalCaptureError => CaptureForest?.CaptureError;
        public string OriginalCaptureReport => CaptureForest?.CaptureReport;

        public void BeginOriginalCapture(Camera camera, int ring, int instances, long triangles, int attempt)
        {
            var forest = CaptureForest ?? throw new InvalidOperationException("No distant object renderer in this world.");
            forest.BeginCapture(camera, objectSystem.infoRegistry, ring, instances, triangles, attempt);
        }

        public string ValidateOriginalFrame() => (CaptureForest ??
            throw new InvalidOperationException("Distant renderer lost during capture.")).ValidateCapture();
        public void AcceptOriginalReference() => CaptureForest.AcceptReference();

        public void EndOriginalCapture() => CaptureForest?.EndCapture();

        public string BackdropTrace => endless != null && endless.Length > 4 && endless[4] is RavineBackdrop ridge
            ? ridge.Trace : "no backdrop";

        public string CaptureWaitReason(Camera camera)
        {
            if (endless == null || endless.Length < 5 || endless[0] is not EndlessTerrain terrain || !terrain.CaptureReady)
                return "terrain streaming";
            if (endless[3] is FarObjectRenderer forest && !forest.CaptureReady)
                return forest.CaptureReport ?? "distant object chunks";
            if (Ravine.IsFlat) return null;
            return endless[4] is RavineBackdrop backdrop ? backdrop.WaitReason(camera) : "missing ravine backdrop";
        }

        internal LongDictionary<ChunkData> TestChunks => mapData;
        internal Stack<ChunkData> TestChunkPool => chunkPool;
        internal void SetTestStore(ChunkStore store) => chunkStore = store;
        internal void SetTestSettings(ChunkGenerationSettings settings) => chunkGenerationSettings = settings;
        internal void SetTestObservers(IEndless[] observers) => endless = observers;
        internal void NotifyTestChunksChanged() => chunkSetVersion++;
#endif
        private LongDictionary<ChunkData> mapData = new();
        private readonly Stack<ChunkData> chunkPool = new(64);
        private long[] evictBuffer = new long[256];
        private ChunkData dirtyHead, dirtyTail;

        private long sampleKey = long.MinValue;
        private ChunkData sampleChunk;

        private long windowCenter;
        private bool hasWindow, ready, disposed, nativeReleased;
        private ViewSector sector;
        private bool simPending;
        private int simShell, simStep;
        private int frame;
        private int lodRingCount;
        private bool evictionPending;
        private float nextEvictionScan;
        private long budgetTicks;
        private long worldTickReached;
        private readonly ErosionBudget erosionBudget = new();

        private AEntity boundPlayer;

        public ChunkGenerationSettings Settings => activeSettings ?? chunkGenerationSettings;
        public RavineProfile Ravine { get; private set; }
        // Highest relief above the ravine elevation; maxTerrainHeight is only the unit of relief.
        public float ReliefHeight { get; private set; } = maxTerrainHeight;
        private static readonly int RavineProfileId = Shader.PropertyToID("_RavineProfile");
        public long WindowCenter => windowCenter;
        public ViewSector Sector => sector;
        public SunReach SunReach { get; private set; }
        public int TerrainBuiltBlocks => (endless != null ? endless[0] as EndlessTerrain : null)?.BuiltBlocks ?? 0;
        public int TerrainActiveBlocks => (endless != null ? endless[0] as EndlessTerrain : null)?.ActiveBlocks ?? 0;
        public int LodRingCount => lodRingCount;
        public int LoadedChunkCount => mapData.Count;

        public long WorldTick
        {
            get
            {
                if (tickRules != null)
                {
                    long tick = (long)math.floor(SimulationClock.TimeD / tickRules.tickSeconds);
                    if (tick > worldTickReached) worldTickReached = tick;
                }
                return worldTickReached;
            }
        }

        private readonly ChunkData[] waterNeighborhood = new ChunkData[9];
        private int chunkSetVersion;
        public int ChunkSetVersion => chunkSetVersion;
        private int streamedChunks;
        private int lookaheadDx, lookaheadDz;
        private int lookaheadVersion = -1;
        private long lookaheadWindow;
        public int UnloadStamp { get; private set; }
        public int EvictionTouchInterval => math.max(1, Settings.evictionIdleFrames / 2);
        private long[] chunkRequests = Array.Empty<long>();
        private int chunkRequestCount;

        public float WaterLevel { get; private set; } = float.MinValue;

        public CollisionTable Collision { get; private set; }

        public Transform terrainTransform, waterTransform;
        public MeshFilter terrainFilter;
        private int seed;
        public int Seed { get => seed; private set => seed = value; }
        private const int DefaultSeed = 16;

        private ObjectSystem objectSystem;
        private NalTickHandler nal;
        private RandomTickService randomTicks;
        private bool ownsTickRules;
        private bool ownsMapEventRules;
        private ChunkStore chunkStore;
        private IDisposable autosaveSubscription;
        private WorldRegistry boundRegistry;
        private string boundWorldId;

        [SerializeField] private Transform viewer;
        [SerializeField] private Vector3 viewerOffset;
        [SerializeField] private GrassSystem grassSystem;
        [SerializeField] private Texture2DArray biomeAlbedo;
        [SerializeField] private WorldTickRules tickRules;
        [SerializeField] private MapEventRules mapEventRules;
        [SerializeField] private FireViewSettings fireView = new();
        [SerializeField] private WildWindViewSettings wildWindView = new();
        [SerializeField] private WeatherViewSettings weatherView = new();
        [SerializeField, Min(0)] private int debugIgniteRadius = 6;
        [SerializeField, Min(1f)] private float debugWeatherRadius = 300f;
        [SerializeField, Min(0.1f)] private float nalApplyBudgetMs = 1f;
        [SerializeField, Min(1)] private int chunkRequestCapacity = 32;
        [SerializeField] private ObjectViewMotionSettings objectMotion = new();
        [SerializeField] private Shader ravineBackdropShader;
        [SerializeField] private Material ravineBackdropMaterial;

        public int ViewRingCount => math.min(lodRingCount, ObjectInfo.MaxVisibleRings);
        public AltitudeSoil AltitudeSoil => tickRules != null ? tickRules.altitudeSoil : AltitudeSoil.Default;
        public int NalRingCount => tickRules != null ? math.min(ViewRingCount, tickRules.nalRings) : ViewRingCount;
        public int NalReach => NalRingCount * WindowSide + chunkScale;
        public RandomTickService RandomTicks => randomTicks;
        public GlobalMapEvents Events { get; private set; }

        public WorldCommandBuffer Commands { get; private set; }
        public WorldCommandStats CommandStats { get; } = new();
        public WorldCommandStats ImmediateStats { get; } = new();

        [NonSerialized] public ChunkGenerator chunkGenerator;
        private ChunkGenerator plateauGenerator;
        private RavineRidge ridge;
        private ExploredRelief explored;
        public Vector3 waterOffset;

        private IEndless[] endless;
        private TerrainHorizonOcclusion terrainHorizon;
        private int horizonLastFrame = -1;
        private Camera horizonOwner;
        private CameraFrustumState horizonCamera;

        public TerrainHorizonOcclusion TerrainHorizon
        {
            get
            {
                Camera camera = Camera.main;
                return camera != null && horizonOwner == camera ? terrainHorizon : null;
            }
        }

        // Returns a conservative opaque-terrain horizon buffer for the camera when enabled and available.
        // Never uses water, grass, foliage, props, or unloaded chunks as occluders.
        public bool TryGetTerrainHorizon(Camera cam, out TerrainHorizonOcclusion horizon)
        {
            horizon = null;
            if (!GraphicsDeviceAvailability.HasDevice || cam == null || cam.orthographic || !hasWindow) return false;
            ref readonly var eff = ref VisibilityRuntime.Effective;
            if (!eff.TerrainHorizonOcclusion) return false;

            terrainHorizon ??= new TerrainHorizonOcclusion();
            int currentFrame = Time.frameCount;
            if (horizonLastFrame == currentFrame && horizonOwner == cam &&
                terrainHorizon.SampleBudget == VisibilityRuntime.Config.HorizonMaxSamplesPerRebuild)
            {
                horizon = terrainHorizon.IsValid ? terrainHorizon : null;
                return horizon != null;
            }
            if (horizonOwner != cam) terrainHorizon.Invalidate();
            horizonLastFrame = currentFrame;
            horizonOwner = cam;

            ref readonly var cfg = ref VisibilityRuntime.Config;
            float maxDist = math.max(WindowSide * chunkSize, (math.max(lodRingCount, 1) * WindowSide + 0.5f) * chunkSize);
            float minDist = math.max(TerrainScale * 8f, chunkSize * 0.25f);
            horizonCamera.Update(cam, 1f);
            float3 camPos = horizonCamera.Valid ? horizonCamera.Position : (float3)cam.transform.position;

            if (terrainHorizon.NeedsRebuild(camPos, cfg.HorizonAzimuthBins, cfg.HorizonRings, minDist, maxDist,
                cfg.HorizonMoveRebuildMeters, cfg.HorizonHeightMargin, cfg.HorizonMaxSamplesPerRebuild))
            {
                long start = VisibilityDiagnostics.Enabled ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
                using (VisibilityDiagnostics.HorizonBuildMarker.Auto())
                {
                    var sampler = new ConservativeTerrainSampler(this);
                    // Opaque terrain ridges sampled at a conservative cell stride matching LOD steps.
                    float cellStep = TerrainScale;
                    terrainHorizon.Rebuild(ref sampler, camPos, cfg.HorizonAzimuthBins, cfg.HorizonRings,
                        minDist, maxDist, cellStep, cfg.HorizonHeightMargin, cfg.HorizonMaxSamplesPerRebuild);
                }
                if (VisibilityDiagnostics.Enabled)
                {
                    VisibilityDiagnostics.EnsureFrame(currentFrame);
                    VisibilityDiagnostics.Current.CpuHorizonMs +=
                        (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                }
            }

            if (VisibilityDiagnostics.Enabled)
            {
                VisibilityDiagnostics.EnsureFrame(currentFrame);
                ref var stats = ref VisibilityDiagnostics.Current;
                stats.HorizonRevision = terrainHorizon.Revision;
                stats.HorizonSampledRings = terrainHorizon.SampledRings;
                stats.HorizonSamples = terrainHorizon.LastSamplesUsed;
            }
            if (!terrainHorizon.IsValid) return false;
            terrainHorizon.SetViewPosition(camPos);
            horizon = terrainHorizon;
            return true;
        }

        public void InvalidateTerrainHorizon()
        {
            terrainHorizon?.Invalidate();
            horizonLastFrame = -1;
        }

        public UniTask SetUpAsync(CancellationToken token)
        {
            CanPersistChunks();
            ServiceLocator.Register(this);

            activeSettings = Settings.ShallowCopy();
            TerrainRevision.Upgrade(activeSettings, true);

            ServiceLocator.Services.TryGet(out WorldRegistry worldRegistry);
            bool worldLoaded = worldRegistry != null && worldRegistry.HasLoadedWorld;
            if (worldLoaded)
            {
                var config = worldRegistry.GetCurrentConfig();
                activeSettings.isRiver = config.generateRivers;
            }
            seed = worldLoaded ? worldRegistry.GetCurrentState().seed : DefaultSeed;
            mapData = new LongDictionary<ChunkData>(256);
            budgetTicks = FrameBudget.TicksFromMs(Settings.frameBudgetMs);

            objectSystem = ServiceLocator.GetService<ObjectSystem>();
            Ravine = RavineProfile.From(Settings);
            if (!Ravine.IsFlat)
            {
                ridge = new RavineRidge(Settings, seed);
                Ravine = Ravine.With(ridge);
            }
            ReliefHeight = maxTerrainHeight * Settings.ReliefCeiling;
            chunkGenerator = new ChunkGenerator(Settings, Ravine, seed, AltitudeSoil);
            plateauGenerator = Ravine.IsFlat ? null : new ChunkGenerator(PlateauSettings(), Ravine, seed, AltitudeSoil);
            if (GraphicsDeviceAvailability.HasDevice)
            {
                Shader.SetGlobalVector(RavineProfileId, new Vector4(Ravine.HalfWidth, Ravine.InvRun, Ravine.Height, Settings.backdropReach));
                ridge?.Publish();
                BiomeShaderGlobals.Apply(Settings, biomeAlbedo);
            }
            if (worldLoaded) BindChunkStore(worldRegistry);

            sector = ViewOrientation.Sector;
            ViewOrientation.SectorChanged += OnSectorChanged;

            BindFirstPlayer();

            if (chunkStore != null && ServiceLocator.Services.TryGet(out AutosaveCoordinator autosave))
                autosaveSubscription = autosave.SubscribeBeforeSave(CheckpointChunksAsync);

            Commands = new WorldCommandBuffer(256);
            Collision?.Dispose();
            Collision = new CollisionTable(objectSystem != null ? objectSystem.infoRegistry : null, BuildScale, Settings.levelHeight);
            chunkRequests = new long[chunkRequestCapacity];
            chunkRequestCount = 0;

            if (tickRules == null)
            {
                tickRules = ScriptableObject.CreateInstance<WorldTickRules>();
                ownsTickRules = true;
                RavineLog.Warning("[MapGenerator] WorldTickRules is not assigned, using defaults");
            }

            if (objectSystem != null)
            {
                randomTicks = new RandomTickService(this, objectSystem.infoRegistry, tickRules);
                if (Settings.endlessFlag[3])
                {
                    nal = new NalTickHandler(this, objectSystem.infoRegistry, randomTicks);
                    randomTicks.Register(nal);
                }

                if (mapEventRules == null)
                {
                    mapEventRules = ScriptableObject.CreateInstance<MapEventRules>();
                    ownsMapEventRules = true;
                    RavineLog.Warning("[MapGenerator] MapEventRules is not assigned, using defaults");
                }
                Events = new GlobalMapEvents(this, objectSystem.infoRegistry, randomTicks, mapEventRules, fireView, wildWindView, weatherView);
            }

            SetupEndless();
            ready = true;
            return UniTask.CompletedTask;
        }

        private void SetupEndless()
        {
            bool terrain = Settings.endlessFlag[0];
            int[] steps = Settings.lodSteps;
            lodRingCount = terrain ? math.min(Settings.maxLodRing, steps?.Length ?? 0) : 0;

            endless = new IEndless[6];
            if (!GraphicsDeviceAvailability.HasDevice) return;
            if (terrain)
                endless[0] = new EndlessTerrain(this, Settings);
            if (Settings.endlessFlag[1])
                endless[1] = new EndlessLiquids(this, Settings);
            if (Settings.endlessFlag[2])
            {
                endless[2] = new EndlessObjects(this, objectSystem, objectMotion);
                if (lodRingCount > 0)
                    endless[3] = new FarObjectRenderer(this, objectSystem, Settings);
            }
            if (terrain && !Ravine.IsFlat)
                endless[4] = CreateBackdrop();
            if (terrain && Settings.fallenLeavesEnabled)
                endless[5] = new FallenLeavesLayer(this, objectSystem, Settings);
        }

        private RavineBackdrop CreateBackdrop()
        {
            if (ravineBackdropMaterial != null)
                return new RavineBackdrop(this, Settings, CreateExplored(), ravineBackdropMaterial, false);

            Shader shader = ravineBackdropShader != null ? ravineBackdropShader : Shader.Find(RavineBackdrop.ShaderName);
            if (shader == null)
            {
                RavineLog.Warning("[MapGenerator] Ravine backdrop shader is not assigned, distant walls are not drawn");
                return null;
            }

            var material = new Material(shader) { name = "RavineBackdrop" };
            Material terrainMaterial = terrainFilter != null && terrainFilter.TryGetComponent(out MeshRenderer terrainRenderer)
                ? terrainRenderer.sharedMaterial
                : null;
            if (terrainMaterial != null) material.CopyMatchingPropertiesFromMaterial(terrainMaterial);
            return new RavineBackdrop(this, Settings, CreateExplored(), material, true);
        }

        private ExploredRelief CreateExplored()
        {
            explored = new ExploredRelief(this);
            if (chunkStore != null) explored.Load(ExploredRelief.PathFor(boundWorldId), seed);
            return explored;
        }

        private void BindFirstPlayer()
        {
            ServiceLocator.Players.PlayerRegistered += BindPlayer;
            ServiceLocator.Players.PlayerUnregistered += UnbindPlayer;
            if (WorldAuthority.TryGetLocalClientId(out ulong localId) &&
                ServiceLocator.Players.TryGetPlayerById(localId, out var player)) BindPlayer(player);
            else if (WorldAuthority.UsesFirstPlayerAsViewer && ServiceLocator.Players.GetAllPlayers().Count > 0)
                BindPlayer(ServiceLocator.Players.GetAllPlayers()[0]);
        }

        private void BindPlayer(AEntity player)
        {
            if (player == null || boundPlayer != null) return;
            if (WorldAuthority.TryGetLocalClientId(out ulong localId))
            {
                if (player.GetEntityComponent<MainComponent>()?.GetClientID() != localId) return;
            }
            else if (!WorldAuthority.UsesFirstPlayerAsViewer) return;
            boundPlayer = player;

            TransformComponent transformComponent = player.GetEntityComponent<TransformComponent>();
            if (transformComponent != null)
                viewer = transformComponent.GetEntityTransform();
        }

        private void UnbindPlayer(AEntity player)
        {
            if (player != boundPlayer) return;
            boundPlayer = null;
            viewer = null;
            if (WorldAuthority.UsesFirstPlayerAsViewer && ServiceLocator.Players.GetAllPlayers().Count > 0)
                BindPlayer(ServiceLocator.Players.GetAllPlayers()[0]);
        }

        private void OnSectorChanged(ViewSector newSector)
        {
            if (newSector == sector) return;

            sector = newSector;
            if (endless != null)
            {
                for (int i = 0; i < endless.Length; i++)
                    if (endless[i] is IViewDirectional directional)
                        directional.SetSector(sector);
            }
            evictionPending = true;
        }

        // Mountains and trees out of the view still shade what is in it.
        private void UpdateSunReach()
        {
            if (lodRingCount == 0) return;
            Light sun = RenderSettings.sun != null ? RenderSettings.sun : WorldDayPhase.Sun;
            if (sun == null) return;

            float limit = (lodRingCount + 0.5f) * SunReach.BlockWorld;
            float z = WindowOriginWorld(windowCenter).z + generationSize * 0.5f;
            float2 span = Ravine.ElevationRange(z - limit, z + limit);
            SunReach reach = SunReach.From(-sun.transform.forward, ReliefHeight + span.y - span.x,
                Settings.farShadowDistance + chunkSize * 0.5f, limit);
            if (reach.Equals(SunReach)) return;

            SunReach = reach;
            for (int i = 0; i < endless.Length; i++)
                if (endless[i] is ISunCaster caster)
                    caster.SetSunReach(reach);
        }

        public bool TryGetViewerPosition(out Vector3 position)
        {
            if (viewer == null)
            {
                position = default;
                return false;
            }
            position = viewer.position + viewerOffset;
            return true;
        }

        public bool TryGetViewerChunk(out int x, out int z)
        {
            x = Position2Int.GetX(windowCenter);
            z = Position2Int.GetY(windowCenter);
            return hasWindow && viewer != null;
        }

        public bool ApplyImmediate(in WorldCommand command) =>
            WorldCommandBuffer.ApplyOne(this, in command, ImmediateStats, Commands);

        private void ApplyWorldCommands()
        {
            if (Commands == null || Commands.Count == 0) return;

            int pendingBefore = Commands.Count;
            long start = FrameBudget.Now;
            Commands.Apply(this, start + FrameBudget.TicksFromMs(nalApplyBudgetMs), CommandStats);
            int applyMs = (int)((FrameBudget.Now - start) * 1000 / System.Diagnostics.Stopwatch.Frequency);

            nal?.OnCommandsApplied(CommandStats, applyMs, pendingBefore, Commands.Count);

            ExtraUpdate();
        }

        public UnityAction<long> onUpdate;

        private void Update()
        {
            if (!ready || boundRegistry?.Exiting == true || boundRegistry?.Finalized == true) return;

            frame = Time.frameCount;
            long deadline = FrameBudget.Now + budgetTicks;

            long center = ComputeWindowCenter();
            if (!hasWindow || center != windowCenter)
                MoveWindow(center);

            ApplyWorldCommands();
            randomTicks?.Update();
            Events?.Tick();
            nal?.Poll();
            FlushDirty();

            if (simPending)
                SupplySimSquare(FrameBudget.Now + (deadline - FrameBudget.Now) / 2);

            SupplyLookahead(FrameBudget.Now + (deadline - FrameBudget.Now) / 2);

            UpdateSunReach();
            for (int i = 0; i < endless.Length; i++)
                endless[i]?.Tick(deadline);

            ProcessChunkRequests(deadline);

            if (evictionPending || Time.unscaledTime >= nextEvictionScan)
                EvictChunks();
        }

        public void ExtraUpdate() => FlushDirty();

        private ChunkGenerationSettings PlateauSettings()
        {
            ChunkGenerationSettings source = plateauSettings;
            if (source == null || source.regions == null || source.regions.Length == 0)
            {
                RavineLog.Warning("[MapGenerator] Plateau settings are not set, the plateau uses the valley settings");
                source = Settings;
            }

            ChunkGenerationSettings plateau = source.ShallowCopy();
            plateau.endlessFlag = Settings.endlessFlag;
            plateau.isRiver = Settings.isRiver;
            TerrainRevision.Upgrade(plateau, false);
            return plateau;
        }

#if UNITY_EDITOR
        public bool EditorUpgradeTerrain()
        {
            bool changed = TerrainRevision.Upgrade(chunkGenerationSettings, true);
            if (plateauSettings?.regions != null && plateauSettings.regions.Length > 0)
                changed |= TerrainRevision.Upgrade(plateauSettings, false);
            return changed;
        }
#endif

        public void BreakUp()
        {
            OnDisable();
        }

        private void OnDisable()
        {
            if (disposed) return;
            disposed = true;
            ready = false;

            ViewOrientation.SectorChanged -= OnSectorChanged;

            ServiceLocator.Players.PlayerRegistered -= BindPlayer;
            ServiceLocator.Players.PlayerUnregistered -= UnbindPlayer;
            boundPlayer = null;

            autosaveSubscription?.Dispose();
            autosaveSubscription = null;
            if (boundRegistry != null) boundRegistry.WorldRenamed -= OnWorldRenamed;
            if (boundRegistry == null || !boundRegistry.InScene) SaveModifiedChunks();
            boundRegistry = null;

            if (endless != null)
            {
                for (int i = 0; i < endless.Length; i++)
                    endless[i]?.Dispose();
            }
        }

        [ContextMenu("Ignite Fire Near Viewer")]
        private void IgniteNearViewer()
        {
            if (viewer == null) return;
            RavineLog.Warning($"[MapGenerator] Ignited {IgniteAround(viewer.position, debugIgniteRadius)} objects near the viewer");
        }

        public int IgniteAround(Vector3 p, int radius)
        {
            FireEvent fire = Events?.Fire;
            if (fire == null || !WorldAuthority.IsAuthority) return 0;

            long centre = FireEvent.CellOf(p.x, p.z);
            int cx = Position2Int.GetX(centre);
            int cz = Position2Int.GetY(centre);
            int lit = 0;
            for (int dz = -radius; dz <= radius && lit < 5; dz++)
            for (int dx = -radius; dx <= radius && lit < 5; dx++)
                if (fire.TryIgnite(Position2Int.Pack(cx + dx, cz + dz))) lit++;
            return lit;
        }

        [ContextMenu("Spawn Rain Near Viewer")]
        private void SpawnRainNearViewer() => SpawnWeatherNearViewer(WeatherKind.Rain);

        [ContextMenu("Spawn Thunderstorm Near Viewer")]
        private void SpawnThunderstormNearViewer() => SpawnWeatherNearViewer(WeatherKind.Thunderstorm);

        [ContextMenu("Spawn Dry Thunderstorm Near Viewer")]
        private void SpawnDryThunderstormNearViewer() => SpawnWeatherNearViewer(WeatherKind.DryThunderstorm);

        private void SpawnWeatherNearViewer(WeatherKind kind)
        {
            if (viewer == null) return;
            RavineLog.Warning($"[MapGenerator] Spawn {kind} near the viewer: {(SpawnWeather(viewer.position, kind) ? "ok" : "no free cell")}");
        }

        public bool SpawnWeather(Vector3 p, WeatherKind kind, float radius = 0f)
        {
            WeatherEvent weather = Events?.Weather;
            if (weather == null || !WorldAuthority.IsAuthority) return false;

            float2 load = kind switch
            {
                WeatherKind.Rain => new float2(0.8f, 0f),
                WeatherKind.DryThunderstorm => new float2(0.1f, 0.9f),
                _ => new float2(0.9f, 0.9f)
            };
            return weather.Spawn(new float2(p.x, p.z), load.x, load.y, radius > 0f ? radius : debugWeatherRadius, weather.Rules.lifeMax);
        }

        private void OnDestroy()
        {
            OnDisable();
            if (nativeReleased) return;
            nativeReleased = true;
            snapshotStaging?.Dispose();
            snapshotStaging = null;

            UnloadStamp++;
            foreach (var cd in mapData) cd.Value.Dispose();
            mapData.Clear();
            dirtyHead = dirtyTail = null;

            while (chunkPool.Count > 0)
                chunkPool.Pop().Dispose();

            sampleChunk = null;
            sampleKey = long.MinValue;

            Events?.Dispose();
            Events = null;
            if (ownsMapEventRules && mapEventRules != null) Destroy(mapEventRules);
            ownsMapEventRules = false;
            nal?.Dispose();
            nal = null;
            randomTicks?.Dispose();
            randomTicks = null;
            if (ownsTickRules && tickRules != null) Destroy(tickRules);
            ownsTickRules = false;
            Commands?.Dispose();
            Commands = null;
            terrainHorizon = null;
            Collision?.Dispose();
            Collision = null;
            chunkGenerator?.Dispose();
            plateauGenerator?.Dispose();
            plateauGenerator = null;
            Ravine = Ravine.WithoutRidge();
            ridge?.Dispose();
            ridge = null;
        }
    }
}
