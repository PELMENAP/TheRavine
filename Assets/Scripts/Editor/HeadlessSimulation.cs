using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Profiling;

[InitializeOnLoad]
public static class HeadlessSimulation
{
    private const string ScenePath = "Assets/Scenes/Main_game 1/FirstAct.unity";
    private const string TempFolder = "Assets/_HeadlessTemp";
    private const string ActiveKey = "HeadlessSimulation.Active";
    private const string SceneKey = "HeadlessSimulation.Scene";
    private const string ScenarioKey = "HeadlessSimulation.Scenario";
    private const string ArmKey = "HeadlessSimulation.Arm";
    private const string RulesKey = "HeadlessSimulation.Rules";
    private const string TempRulesKey = "HeadlessSimulation.TempRules";
    private const string TempDebugKey = "HeadlessSimulation.TempDebug";
    private const string SecondsKey = "HeadlessSimulation.Seconds";
    private const string TicksKey = "HeadlessSimulation.Ticks";
    private const string LastKey = "HeadlessSimulation.Last";
    private const string IndexKey = "HeadlessSimulation.Index";
    private const string OutKey = "HeadlessSimulation.Out";
    private const string FpsKey = "HeadlessSimulation.Fps";
    private const string WallKey = "HeadlessSimulation.Wall";
    private const string FailureKey = "HeadlessSimulation.Failure";
    private const string StartUtcKey = "HeadlessSimulation.StartUtc";
    private const string StartFrameKey = "HeadlessSimulation.StartFrame";
    private const string StartWallKey = "HeadlessSimulation.StartWall";
    private const string StoppingKey = "HeadlessSimulation.Stopping";
    private const string SetKey = "HeadlessSimulation.Set";
    private const string MetaKey = "HeadlessSimulation.Meta";
    private const string TempScenarioKey = "HeadlessSimulation.TempScenario";
    private const string RuntimeKey = "HeadlessSimulation.Runtime";
    private const string DebugDirKey = "HeadlessSimulation.DebugDir";
    private const string RenderKey = "HeadlessSimulation.Render";
    private const string LogPrefix = "[HeadlessSimulation] ";
    private const string LifeLevers = "lifeLeversEnabled";
    private const string LogFile = "simulation_log_";

    static HeadlessSimulation()
    {
        if (SessionState.GetBool(ActiveKey, false)) Subscribe();
    }

    public static void GenerateEcology()
    {
        const string control = SimulationRulesMenu.RulesPath;
        const string candidate = "Assets/Scripts/EntitySystem/AI/SelectionCandidate.asset";
        if (File.Exists(candidate) || !AssetDatabase.CopyAsset(control, candidate))
            throw new InvalidOperationException("Cannot create new candidate at " + candidate);
        AssetDatabase.ImportAsset(candidate);
        var copy = AssetDatabase.LoadAssetAtPath<SimulationRules>(candidate);
        var so = new SerializedObject(copy);
        if (!SimulationRulesMenu.SelectionCandidate(so))
            throw new InvalidOperationException("Cannot apply ecological settings to " + candidate);
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(copy);
        AssetDatabase.SaveAssetIfDirty(copy);
        Debug.Log(LogPrefix + "candidate " + JsonUtility.ToJson(copy));
    }

    public static void Run()
    {
        try
        {
            string[] args = Environment.GetCommandLineArgs();
            string scene = ReadString(args, "-simScene", ScenePath);
            string rules = ReadString(args, "-simRules", string.Empty);
            string scenario = ReadString(args, "-simScenario", string.Empty);
            string arm = ReadString(args, "-simArm", string.Empty);
            float seconds = ReadFloat(args, "-simSeconds", 0f);
            int ticks = ReadInt(args, "-simTicks", 0);
            int replicates = ReadInt(args, "-simReplicates", 1);
            int first = ReadInt(args, "-simFirstReplicate", 0);
            string output = ReadString(args, "-simOut", string.Empty);
            int fps = ReadInt(args, "-simFps", 30);
            float wall = ReadFloat(args, "-simWallSeconds", 0f);
            // Benchmark overrides, applied to the scene's EntityManager, to a temporary copy of the rules and to a temporary
            // scenario, never to the committed assets: -simSet "manager.maxPopulation=2000;debug.perfColumnsEnabled=true".
            string overrides = ReadString(args, "-simSet", string.Empty);
            bool meta = ReadString(args, "-simMeta", "0") == "1";
            bool rendered = !string.IsNullOrEmpty(ReadString(args, "-benchRenderOut", string.Empty));
            if (!rendered && (!Application.isBatchMode || GraphicsDeviceAvailability.HasDevice))
                throw new ArgumentException("Background experiments require -batchmode -nographics");
            if (rendered && Application.isBatchMode)
                throw new ArgumentException("Rendered benchmarks require an interactive editor");
            ParseOverrides(overrides);

            if (seconds <= 0f && ticks <= 0) throw new ArgumentException("set -simSeconds or -simTicks");
            if (replicates < 1) throw new ArgumentException("-simReplicates must be at least 1");
            if (first < 0) throw new ArgumentException("-simFirstReplicate must not be negative");
            if (fps < 1) throw new ArgumentException("-simFps must be at least 1");
            if (string.IsNullOrEmpty(output)) throw new ArgumentException("set -simOut");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scene) == null) throw new ArgumentException($"scene not found: {scene}");

            if (!string.IsNullOrEmpty(scenario) && AssetDatabase.LoadAssetAtPath<ExperimentScenario>(scenario) == null)
                throw new ArgumentException($"ExperimentScenario not found: {scenario}");
            if (arm.Length > 0 && arm != "control" && arm != "null_policy")
                throw new ArgumentException("-simArm must be control or null_policy");

            Directory.CreateDirectory(output);

            SessionState.SetBool(ActiveKey, true);
            SessionState.SetString(SceneKey, scene);
            SessionState.SetString(RulesKey, rules);
            SessionState.SetString(ScenarioKey, scenario);
            SessionState.SetString(ArmKey, arm);
            SessionState.SetString(TempRulesKey, string.Empty);
            SessionState.SetFloat(SecondsKey, seconds);
            SessionState.SetInt(TicksKey, ticks);
            SessionState.SetInt(IndexKey, first);
            SessionState.SetInt(LastKey, first + replicates - 1);
            SessionState.SetString(OutKey, Path.GetFullPath(output));
            SessionState.SetInt(FpsKey, fps);
            SessionState.SetFloat(WallKey, wall);
            SessionState.SetString(FailureKey, string.Empty);
            SessionState.SetString(SetKey, overrides);
            SessionState.SetBool(MetaKey, meta);
            SessionState.SetString(TempScenarioKey, string.Empty);
            SessionState.SetBool(RenderKey, rendered);

            Subscribe();
            StartReplicate();
        }
        catch (Exception e)
        {
            Debug.LogError(LogPrefix + e);
            Finish(1);
        }
    }

    private static void Subscribe()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        EditorApplication.update -= Poll;
        EditorApplication.update += Poll;
        Application.logMessageReceived -= OnLog;
        Application.logMessageReceived += OnLog;
    }

    private static void StartReplicate()
    {
        SessionState.SetBool(StoppingKey, false);
        SessionState.SetString(FailureKey, string.Empty);

        bool rendered = SessionState.GetBool(RenderKey, false);
        if (!rendered)
        {
            Silence();
            EditorSceneManager.playModeStartScene = null;
        }
        var scene = EditorSceneManager.OpenScene(SessionState.GetString(SceneKey, ScenePath), OpenSceneMode.Single);
        var manager = SingleService<EntityManager>(scene.GetRootGameObjects());
        if (!rendered)
        {
            manager = PrepareWorld(scene, manager);
            var world = manager.GetComponent<ExperimentWorld>();
            int index = SessionState.GetInt(IndexKey, 0);
            world.directory = Path.Combine(SessionState.GetString(OutKey, ""), $"r{index:D3}_world");
            SessionState.SetString(DebugDirKey, Path.Combine(world.directory, "debug"));
        }

        string rulesPath = SessionState.GetString(RulesKey, string.Empty);
        SimulationRules rules = string.IsNullOrEmpty(rulesPath) ? null : AssetDatabase.LoadAssetAtPath<SimulationRules>(rulesPath);
        if (!string.IsNullOrEmpty(rulesPath) && rules == null) throw new ArgumentException($"SimulationRules not found: {rulesPath}");

        var managerObject = new SerializedObject(manager);
        var rulesProperty = managerObject.FindProperty("rules");
        if (rules == null) rules = rulesProperty.objectReferenceValue as SimulationRules;
        if (rules == null) throw new InvalidOperationException("the EntityManager has no SimulationRules assigned");

        string scenarioPath = SessionState.GetString(ScenarioKey, string.Empty);
        string arm = SessionState.GetString(ArmKey, string.Empty);
        var overrides = ParseOverrides(SessionState.GetString(SetKey, string.Empty));
        if (scenarioPath.Length > 0)
        {
            managerObject.FindProperty("scenario").objectReferenceValue = AssetDatabase.LoadAssetAtPath<ExperimentScenario>(scenarioPath);
        }
        if (HasScope(overrides, "scenario"))
            managerObject.FindProperty("scenario").objectReferenceValue = PrepareScenario(managerObject.FindProperty("scenario").objectReferenceValue as ExperimentScenario, overrides);
        if (arm.Length > 0) managerObject.FindProperty("useSavedBrain").boolValue = false;
        ApplyOverrides(managerObject, overrides, "manager");

        SessionState.SetString(RulesKey, AssetDatabase.GetAssetPath(rules));
        rules = PrepareRules(rules, arm, overrides);
        rulesProperty.objectReferenceValue = rules;
        var debugProperty = managerObject.FindProperty("debugSettings");
        if (debugProperty != null)
            debugProperty.objectReferenceValue = PrepareDebugSettings(debugProperty.objectReferenceValue as ColonyDebugSettings, overrides);
        managerObject.ApplyModifiedPropertiesWithoutUndo();

        // The scene asset and the original prefabs stay untouched.
        if (!manager.gameObject.activeSelf) manager.gameObject.SetActive(true);
        if (rendered) manager.gameObject.AddComponent<RenderedBenchmark>();

        SessionState.SetString(StartUtcKey, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
        Debug.Log($"{LogPrefix}replicate {SessionState.GetInt(IndexKey, 0)}: scene {SessionState.GetString(SceneKey, ScenePath)}, rules {AssetDatabase.GetAssetPath(rules)}");
        _tripBufferReady = false;
        EditorApplication.EnterPlaymode();
    }

    private static void Silence()
    {
        AudioListener.pause = true;
        AudioListener.volume = 0f;
    }

    private static T SingleService<T>(GameObject[] roots, bool optional = false) where T : MonoBehaviour
    {
        var items = roots.SelectMany(root => root.GetComponentsInChildren<T>(true)).ToArray();
        if (optional && items.Length == 0) return null;
        if (items.Length != 1) throw new InvalidOperationException($"Expected one {typeof(T).Name}, found {items.Length}");
        return items[0];
    }

    private static EntityManager PrepareWorld(UnityEngine.SceneManagement.Scene scene, EntityManager source)
    {
        T CopyService<T>(T component) where T : MonoBehaviour
        {
            var go = new GameObject(typeof(T).Name);
            if (go.scene != scene) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, scene);
            var target = go.AddComponent<T>();
            target.transform.SetPositionAndRotation(component.transform.position, component.transform.rotation);
            EditorUtility.CopySerializedManagedFieldsOnly(component, target);
            return target;
        }

        // Disabling a script still permits Awake. Keep the authored hierarchy inactive,
        // including the menu bootstrap, and copy only the services needed by the simulation.
        var roots = scene.GetRootGameObjects();
        foreach (var root in roots) root.SetActive(false);
        var objects = SingleService<ObjectSystem>(roots);
        var map = SingleService<MapGenerator>(roots);
        var day = SingleService<DayCycle>(roots, true);
        var wind = SingleService<WindField>(roots, true);
        var manager = CopyService(source);
        var world = manager.gameObject.AddComponent<ExperimentWorld>();
        world.objects = CopyService(objects);
        world.map = CopyService(map);
        if (day != null)
        {
            world.day = CopyService(day);
            world.day.GetComponent<Light>().enabled = false;
        }
        if (wind != null)
        {
            var field = CopyService(wind);
            EditorUtility.CopySerialized(wind.GetComponent<WindZone>(), field.GetComponent<WindZone>());
        }

        // The motor uses Awake and needs an active Transform. Keep the template under
        // an inactive parent so only its spawned copies participate.
        var settings = new SerializedObject(manager);
        var prefab = settings.FindProperty("entityPrefab");
        var original = (GameObject)prefab.objectReferenceValue;
        var originalModel = new SerializedObject(original.GetComponent<EntityViewModel>());
        var motor = CopyService((SurfaceMotor)originalModel.FindProperty("motor").objectReferenceValue);
        motor.transform.SetParent(source.transform, false);
        motor.transform.localScale = original.transform.localScale;
        var model = new SerializedObject(motor.gameObject.AddComponent<EntityViewModel>());
        model.FindProperty("motor").objectReferenceValue = motor;
        model.ApplyModifiedPropertiesWithoutUndo();
        prefab.objectReferenceValue = motor.gameObject;
        settings.ApplyModifiedPropertiesWithoutUndo();
        return manager;
    }

    private static void CheckIsolation()
    {
        if (!AudioListener.pause || AudioListener.volume != 0f)
            throw new InvalidOperationException("Background audio is enabled");
        if (GraphicsDeviceAvailability.HasDevice || WorldAuthority.Role != WorldRole.Offline ||
            ServiceLocator.Players.GetAllPlayers().Count != 0 || UnityEngine.Object.FindAnyObjectByType<ExperimentWorld>() == null)
            throw new InvalidOperationException("Expected an offline experiment without graphics or players");

        Reject<AudioListener>();
        Reject<AudioSource>();
        Reject<Camera>();
        Reject<Canvas>();
        Reject<UnityEngine.UIElements.UIDocument>();
        Reject<Unity.Netcode.NetworkManager>();
        Reject<SpeechAudioPlayer>();
        Reject<SpeechLabelFeed>();

        static void Reject<T>() where T : Component
        {
            var component = UnityEngine.Object.FindAnyObjectByType<T>();
            if (component != null)
                throw new InvalidOperationException($"Unexpected {typeof(T).Name} on {component.name} in background experiment");
        }
    }

    private static ColonyDebugSettings PrepareDebugSettings(ColonyDebugSettings existing, List<KeyValuePair<string, string>> overrides)
    {
        if (!AssetDatabase.IsValidFolder(TempFolder)) AssetDatabase.CreateFolder("Assets", "_HeadlessTemp");
        string previous = SessionState.GetString(TempDebugKey, string.Empty);
        if (previous.Length > 0) AssetDatabase.DeleteAsset(previous);
        string path = AssetDatabase.GenerateUniqueAssetPath($"{TempFolder}/ColonyDebugSettings.headless.asset");
        ColonyDebugSettings copy;
        if (existing != null && AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(existing), path))
        {
            AssetDatabase.ImportAsset(path);
            copy = AssetDatabase.LoadAssetAtPath<ColonyDebugSettings>(path);
        }
        else
        {
            copy = ScriptableObject.CreateInstance<ColonyDebugSettings>();
            AssetDatabase.CreateAsset(copy, path);
        }
        SessionState.SetString(TempDebugKey, path);
        var copyObject = new SerializedObject(copy);
        copyObject.FindProperty("simulationLogEnabled").boolValue = true;
        ApplyOverrides(copyObject, overrides, "debug");
        if (!SessionState.GetBool(RenderKey, false)) copyObject.FindProperty("showNestViews").boolValue = false;
        copyObject.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(copy);
        AssetDatabase.SaveAssetIfDirty(copy);
        return copy;
    }

    private static SimulationRules PrepareRules(SimulationRules rules, string arm, List<KeyValuePair<string, string>> overrides)
    {
        var serialized = new SerializedObject(rules);
        var levers = serialized.FindProperty(LifeLevers);
        if (levers == null) throw new InvalidOperationException($"SimulationRules has no {LifeLevers}");
        if (!levers.boolValue && arm.Length == 0 && !HasScope(overrides, "rules")) return rules;

        if (!AssetDatabase.IsValidFolder(TempFolder)) AssetDatabase.CreateFolder("Assets", "_HeadlessTemp");
        string previous = SessionState.GetString(TempRulesKey, string.Empty);
        if (previous.Length > 0) AssetDatabase.DeleteAsset(previous);
        string path = AssetDatabase.GenerateUniqueAssetPath($"{TempFolder}/{rules.name}.headless.asset");
        if (!AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(rules), path)) throw new InvalidOperationException($"cannot copy {rules.name} to {path}");
        SessionState.SetString(TempRulesKey, path);
        AssetDatabase.ImportAsset(path);
        var copy = AssetDatabase.LoadAssetAtPath<SimulationRules>(path);
        var copyObject = new SerializedObject(copy);
        // Measured runs keep the exact step; an override that names the flag comes after this line and wins.
        copyObject.FindProperty(LifeLevers).boolValue = false;
        ApplyOverrides(copyObject, overrides, "rules");
        if (arm.Length > 0)
        {
            for (int a = (int)ColonyArm.Control + 1; a < (int)ColonyArm.Count; a++)
            {
                var colonyArm = (ColonyArm)a;
                var fraction = copyObject.FindProperty($"arm{colonyArm}Fraction");
                if (fraction == null) throw new InvalidOperationException($"missing arm fraction: {colonyArm}");
                fraction.floatValue = colonyArm == ColonyArm.NullPolicy && arm == "null_policy" ? 1f : 0f;
            }
        }
        copyObject.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(copy);
        AssetDatabase.SaveAssetIfDirty(copy);
        return copy;
    }

    // "scope.property=value;scope.property=value". Scopes: manager, rules, scenario, debug. A property is a serialized field name.
    private static List<KeyValuePair<string, string>> ParseOverrides(string text)
    {
        var result = new List<KeyValuePair<string, string>>();
        if (string.IsNullOrEmpty(text)) return result;
        foreach (string part in text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            int dot = part.IndexOf('.');
            if (eq < 3 || dot < 1 || dot > eq - 2) throw new ArgumentException($"-simSet entry must be scope.property=value: {part}");
            string scope = part.Substring(0, dot);
            if (scope != "manager" && scope != "rules" && scope != "scenario" && scope != "debug") throw new ArgumentException($"-simSet scope must be manager, rules, scenario or debug: {part}");
            result.Add(new KeyValuePair<string, string>(part.Substring(0, eq).Trim(), part.Substring(eq + 1).Trim()));
        }
        return result;
    }

    private static bool HasScope(List<KeyValuePair<string, string>> overrides, string scope)
    {
        string prefix = scope + ".";
        foreach (var pair in overrides)
            if (pair.Key.StartsWith(prefix, StringComparison.Ordinal)) return true;
        return false;
    }

    private static void ApplyOverrides(SerializedObject target, List<KeyValuePair<string, string>> overrides, string scope)
    {
        string prefix = scope + ".";
        foreach (var pair in overrides)
        {
            if (!pair.Key.StartsWith(prefix, StringComparison.Ordinal)) continue;
            string name = pair.Key.Substring(prefix.Length);
            var property = target.FindProperty(name);
            if (property == null) throw new ArgumentException($"-simSet: {scope} has no serialized field {name}");
            switch (property.propertyType)
            {
                case SerializedPropertyType.Boolean:
                    property.boolValue = pair.Value == "1" || string.Equals(pair.Value, "true", StringComparison.OrdinalIgnoreCase);
                    break;
                case SerializedPropertyType.Integer:
                    property.intValue = int.Parse(pair.Value, NumberStyles.Integer, CultureInfo.InvariantCulture);
                    break;
                case SerializedPropertyType.Float:
                    property.floatValue = float.Parse(pair.Value, NumberStyles.Float, CultureInfo.InvariantCulture);
                    break;
                case SerializedPropertyType.String:
                    property.stringValue = pair.Value;
                    break;
                default:
                    throw new ArgumentException($"-simSet: {pair.Key} has an unsupported type {property.propertyType}");
            }
        }
        target.ApplyModifiedPropertiesWithoutUndo();
    }

    // The scenario of the run as a temporary asset: a copy of the one the scene uses (or a default one) with the overrides.
    // scenario.colonyCount resizes the colony list and spreads the nests along x, scenario.colonySpacing apart (default 300).
    private static ExperimentScenario PrepareScenario(ExperimentScenario source, List<KeyValuePair<string, string>> overrides)
    {
        if (!AssetDatabase.IsValidFolder(TempFolder)) AssetDatabase.CreateFolder("Assets", "_HeadlessTemp");
        string previous = SessionState.GetString(TempScenarioKey, string.Empty);
        if (previous.Length > 0) AssetDatabase.DeleteAsset(previous);

        string path = AssetDatabase.GenerateUniqueAssetPath($"{TempFolder}/scenario.headless.asset");
        string sourcePath = source != null ? AssetDatabase.GetAssetPath(source) : string.Empty;
        if (sourcePath.Length > 0)
        {
            if (!AssetDatabase.CopyAsset(sourcePath, path)) throw new InvalidOperationException($"cannot copy {sourcePath} to {path}");
        }
        else AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<ExperimentScenario>(), path);
        SessionState.SetString(TempScenarioKey, path);
        AssetDatabase.ImportAsset(path);

        var copy = AssetDatabase.LoadAssetAtPath<ExperimentScenario>(path);
        var so = new SerializedObject(copy);
        float spacing = 300f;
        int colonies = -1;
        var rest = new List<KeyValuePair<string, string>>();
        foreach (var pair in overrides)
        {
            if (pair.Key == "scenario.colonyCount") colonies = int.Parse(pair.Value, NumberStyles.Integer, CultureInfo.InvariantCulture);
            else if (pair.Key == "scenario.colonySpacing") spacing = float.Parse(pair.Value, NumberStyles.Float, CultureInfo.InvariantCulture);
            else rest.Add(pair);
        }
        if (colonies >= 0)
        {
            if (colonies > ExperimentScenario.MaxColonies) throw new ArgumentException($"scenario.colonyCount is above {ExperimentScenario.MaxColonies}");
            var list = so.FindProperty("colonies");
            list.arraySize = colonies;
            for (int i = 0; i < colonies; i++)
                list.GetArrayElementAtIndex(i).FindPropertyRelative("nestOffset").vector2Value = new Vector2((i - (colonies - 1) * 0.5f) * spacing, 0f);
        }
        ApplyOverrides(so, rest, "scenario");
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(copy);
        AssetDatabase.SaveAssetIfDirty(copy);
        return copy;
    }

    // Read in play mode just before it ends: what the run held, for the benchmark metadata file.
    [Serializable]
    private sealed class RuntimeStats
    {
        public bool bound, biosphere, critters;
        public float clockStep;
        public int saveVersion;
        public float[] worldVariance, codex;
        public float usefulFuel, insulated;
        public int renderedCells = -1;
        public float detritus;
        public int heatSaturation, streamOverflows, tripOverflow, cellLineages, maxGeneration;
        public EnergyLedger.Trip[] trips;
        public string systems;
        public string actualScenario;
        public string effectiveRules;
        public EnergyLedger.Cohort[] cohorts;
        public int frames;
        public double sim_seconds;
        public double wall_seconds;
        public int population;
        public long mono_used_bytes;
        public long total_allocated_bytes;
        public long total_reserved_bytes;
        public long gc_total_bytes;
    }

    private static void CaptureRuntime()
    {
        var stats = new RuntimeStats
        {
            frames = Time.frameCount - SessionState.GetInt(StartFrameKey, 0),
            sim_seconds = SimulationClock.TimeD,
            mono_used_bytes = Profiler.GetMonoUsedSizeLong(),
            total_allocated_bytes = Profiler.GetTotalAllocatedMemoryLong(),
            total_reserved_bytes = Profiler.GetTotalReservedMemoryLong(),
            gc_total_bytes = GC.GetTotalMemory(false),
        };
        if (double.TryParse(SessionState.GetString(StartWallKey, "0"), NumberStyles.Float, CultureInfo.InvariantCulture, out double started))
            stats.wall_seconds = EditorApplication.timeSinceStartup - started;
        var manager = UnityEngine.Object.FindAnyObjectByType<EntityManager>();
        stats.clockStep = SimulationClock.DeltaTime;
        stats.saveVersion = TheRavine.Base.PopulationSnapshot.Version;
        stats.bound = SimulationRules.IsBound;
        if (stats.bound)
        {
            stats.effectiveRules = JsonUtility.ToJson(SimulationRules.Active);
            stats.systems = SimulationRules.Active.SystemFlagsLabel();
        }
        if (manager != null)
        {
            var scenario = new SerializedObject(manager).FindProperty("scenario").objectReferenceValue;
            if (scenario != null) stats.actualScenario = JsonUtility.ToJson(scenario);
            stats.population = manager.AgentCount;
            stats.biosphere = manager.Biosphere != null;
            stats.critters = manager.CrittersRunning;
            stats.worldVariance = manager.WorldVariance;
            if (manager.Codex != null)
            {
                stats.codex = new float[manager.Codex.Axes];
                for (int i = 0; i < stats.codex.Length; i++) stats.codex[i] = manager.Codex.EffectiveMultiplier(i);
            }
            if (manager.HeatField != null)
            {
                stats.usefulFuel = manager.HeatField.UsefulFuel;
                stats.insulated = manager.HeatField.Insulated;
                stats.heatSaturation = manager.HeatField.Saturations;
            }
            stats.tripOverflow = manager.Energy.TripOverflow;
            if (manager.Energy.Trips != null)
            {
                stats.trips = new EnergyLedger.Trip[manager.Energy.TripCount];
                Array.Copy(manager.Energy.Trips, stats.trips, stats.trips.Length);
            }
            if (manager.Biosphere != null)
            {
                var bio = manager.Biosphere;
                bio.CompletePending();
                stats.renderedCells = bio.Submitted;
                stats.detritus = bio.DetritusStock;
                stats.streamOverflows = bio.StreamOverflows;
                var roots = new HashSet<uint>();
                for (int i = 0; i < bio.ChunkCount; i++)
                {
                    var chunk = bio.Chunks[i];
                    for (int j = 0; j < chunk.CellCount; j++)
                    {
                        roots.Add(chunk.Lineage[j]);
                        stats.maxGeneration = Math.Max(stats.maxGeneration, chunk.Generation[j]);
                    }
                }
                stats.cellLineages = roots.Count;
            }
            stats.cohorts = manager.Energy.Cohorts;
        }
        SessionState.SetString(RuntimeKey, JsonUtility.ToJson(stats));
    }

    [Serializable]
    private sealed class RunMeta
    {
        public int schema = 1;
        public int replicate;
        public string unity_version;
        public string os;
        public string cpu;
        public int cpu_threads;
        public int system_memory_mb;
        public string gpu;
        public string graphics_api;
        public string build_configuration;
        public string scripting_backend;
        public string burst;
        public bool jobs_debugger;
        public string leak_detection;
        public string scene;
        public string mode;
        public string rules;
        public string scenario;
        public string overrides;
        public float fps;
        public float seconds;
        public int ticks;
        public RuntimeStats runtime;
    }

    private static void WriteMeta(int index)
    {
        if (!SessionState.GetBool(MetaKey, false)) return;
        try
        {
            string rules = SessionState.GetString(RulesKey, string.Empty);
            var meta = new RunMeta
            {
                replicate = index,
                mode = SessionState.GetBool(RenderKey, false) ? "rendered" : "simulation_only",
                unity_version = Application.unityVersion,
                os = SystemInfo.operatingSystem,
                cpu = SystemInfo.processorModel,
                cpu_threads = SystemInfo.processorCount,
                system_memory_mb = SystemInfo.systemMemorySize,
                gpu = SystemInfo.graphicsDeviceName,
                graphics_api = SystemInfo.graphicsDeviceType.ToString(),
                // The editor runs the simulation on Mono; the standalone setting is what a player build would use.
                build_configuration = SessionState.GetBool(RenderKey, false) ? "editor-rendered" : "editor-batchmode",
                scripting_backend = "Mono (editor); standalone setting " + PlayerSettings.GetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Standalone),
                burst = EditorPrefs.GetBool("BurstCompilation", true) ? "enabled (editor preference)" : "disabled (editor preference)",
                jobs_debugger = Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobDebuggerEnabled,
                leak_detection = Unity.Collections.NativeLeakDetection.Mode.ToString(),
                scene = SessionState.GetString(SceneKey, ScenePath),
                rules = rules.Length > 0 ? rules : "scene default",
                scenario = SessionState.GetString(ScenarioKey, string.Empty),
                overrides = SessionState.GetString(SetKey, string.Empty),
                fps = SessionState.GetInt(FpsKey, 30),
                seconds = SessionState.GetFloat(SecondsKey, 0f),
                ticks = SessionState.GetInt(TicksKey, 0),
            };
            string runtime = SessionState.GetString(RuntimeKey, string.Empty);
            if (runtime.Length > 0) meta.runtime = JsonUtility.FromJson<RuntimeStats>(runtime);
            File.WriteAllText(Path.Combine(SessionState.GetString(OutKey, string.Empty), $"r{index:D3}_bench_meta.json"), JsonUtility.ToJson(meta, true));
        }
        catch (Exception e)
        {
            throw new IOException("Unable to write benchmark metadata", e);
        }
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (!SessionState.GetBool(ActiveKey, false)) return;
        try
        {
            switch (state)
            {
                case PlayModeStateChange.ExitingEditMode:
                    SimulationClock.Reset();
                    SeasonClock.Reset();
                    break;
                case PlayModeStateChange.EnteredPlayMode:
                    if (!SessionState.GetBool(RenderKey, false))
                    {
                        Silence();
                        CheckIsolation();
                        Debug.Log(LogPrefix + "simulation_only: offline, audio paused, no player, camera or UI");
                    }
                    Application.targetFrameRate = -1;
                    QualitySettings.vSyncCount = 0;
                    Time.captureFramerate = SessionState.GetInt(FpsKey, 30);
                    SessionState.SetInt(StartFrameKey, Time.frameCount);
                    SessionState.SetString(StartWallKey, EditorApplication.timeSinceStartup.ToString("R", CultureInfo.InvariantCulture));
                    break;
                case PlayModeStateChange.EnteredEditMode:
                    CompleteReplicate();
                    break;
            }
        }
        catch (Exception e)
        {
            Debug.LogError(LogPrefix + e);
            Finish(1);
        }
    }

    private static bool _tripBufferReady;

    private static void Poll()
    {
        if (!SessionState.GetBool(ActiveKey, false)) return;
        if (!EditorApplication.isPlaying || SessionState.GetBool(StoppingKey, false)) return;
        if (EditorApplication.isPaused)
        {
            if (SessionState.GetBool(RenderKey, false)) return;
            if (SessionState.GetString(FailureKey, "").Length == 0)
                SessionState.SetString(FailureKey, "Unexpected pause in background experiment");
        }

        if (!SessionState.GetBool(RenderKey, false) && (!AudioListener.pause || AudioListener.volume != 0f))
        {
            Silence();
            SessionState.SetString(FailureKey, "Experiment audio was re-enabled");
        }

        if (SessionState.GetBool(MetaKey, false) && !_tripBufferReady && SessionState.GetString(FailureKey, "").Length == 0)
        {
            var manager = UnityEngine.Object.FindAnyObjectByType<EntityManager>();
            if (manager != null)
            {
                manager.Energy.Trips = new EnergyLedger.Trip[16384];
                _tripBufferReady = true;
            }
        }

        string failure = SessionState.GetString(FailureKey, string.Empty);
        bool stop = failure.Length > 0;

        if (!stop)
        {
            float seconds = SessionState.GetFloat(SecondsKey, 0f);
            int ticks = SessionState.GetInt(TicksKey, 0);
            if (seconds > 0f && SimulationClock.TimeD >= seconds) stop = true;
            if (ticks > 0 && Time.frameCount - SessionState.GetInt(StartFrameKey, 0) >= ticks) stop = true;
        }

        if (!stop)
        {
            float wall = SessionState.GetFloat(WallKey, 0f);
            if (wall > 0f && double.TryParse(SessionState.GetString(StartWallKey, "0"), NumberStyles.Float, CultureInfo.InvariantCulture, out double started)
                && EditorApplication.timeSinceStartup - started > wall)
            {
                SessionState.SetString(FailureKey, $"wall-clock limit of {wall.ToString(CultureInfo.InvariantCulture)} s reached at simulation time {SimulationClock.TimeD.ToString("F1", CultureInfo.InvariantCulture)} s");
                stop = true;
            }
        }

        if (!stop) return;
        SessionState.SetBool(StoppingKey, true);
        if (failure.Length == 0 && !SessionState.GetBool(RenderKey, false))
        {
            try
            {
                CheckIsolation();
                var manager = UnityEngine.Object.FindAnyObjectByType<EntityManager>();
                if (manager == null || !manager.PopulationReady)
                    throw new InvalidOperationException("Run ended before population startup");
            }
            catch (Exception ex) { SessionState.SetString(FailureKey, ex.Message); }
        }
        if (SessionState.GetBool(MetaKey, false) && SessionState.GetString(FailureKey, "").Length == 0)
        {
            try { CaptureRuntime(); }
            catch (Exception ex) { SessionState.SetString(FailureKey, ex.ToString()); }
        }
        EditorApplication.ExitPlaymode();
    }

    private static void OnLog(string condition, string stackTrace, LogType type)
    {
        if (type != LogType.Exception && type != LogType.Error) return;
        if (!SessionState.GetBool(ActiveKey, false) || type == LogType.Error && SessionState.GetBool(RenderKey, false)) return;
        if (SessionState.GetString(FailureKey, string.Empty).Length > 0) return;
        SessionState.SetString(FailureKey, condition);
    }

    private static void CompleteReplicate()
    {
        string failure = SessionState.GetString(FailureKey, string.Empty);
        int index = SessionState.GetInt(IndexKey, 0);
        if (failure.Length == 0) CollectOutputs(index, out failure);

        if (failure.Length > 0)
        {
            Debug.LogError($"{LogPrefix}replicate {index} failed: {failure}");
            Finish(1);
            return;
        }

        WriteMeta(index);
        Debug.Log($"{LogPrefix}replicate {index} done");
        if (index >= SessionState.GetInt(LastKey, index))
        {
            Finish(0);
            return;
        }

        SessionState.SetInt(IndexKey, index + 1);
        StartReplicate();
    }

    private static bool CollectOutputs(int index, out string failure)
    {
        failure = string.Empty;
        string output = SessionState.GetString(OutKey, string.Empty);
        string source = SessionState.GetBool(RenderKey, false) ? NeuralModelStorage.DebugDirectory : SessionState.GetString(DebugDirKey, "");
        long.TryParse(SessionState.GetString(StartUtcKey, "0"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long startTicks);
        DateTime since = new DateTime(startTicks, DateTimeKind.Utc).AddSeconds(-1);

        bool hasSimulationLog = false;
        if (Directory.Exists(source))
        {
            foreach (string file in Directory.GetFiles(source))
            {
                string ext = Path.GetExtension(file);
                if (ext != ".csv" && ext != ".json") continue;
                if (File.GetLastWriteTimeUtc(file) < since) continue;
                string name = Path.GetFileName(file);
                string target = Path.Combine(output, $"r{index:D3}_{name}");
                if (File.Exists(target)) File.Delete(target);
                File.Move(file, target);
                if (name.StartsWith(LogFile, StringComparison.Ordinal)) hasSimulationLog = true;
            }
        }

        if (!hasSimulationLog)
        {
            failure = $"no {LogFile}*.csv was written to {source}: the simulation did not start or simulationLogEnabled is off";
            return false;
        }
        return true;
    }

    private static void Finish(int code)
    {
        string temp = SessionState.GetString(TempRulesKey, string.Empty);
        if (!string.IsNullOrEmpty(temp)) AssetDatabase.DeleteAsset(temp);
        string tempDebug = SessionState.GetString(TempDebugKey, string.Empty);
        if (!string.IsNullOrEmpty(tempDebug)) AssetDatabase.DeleteAsset(tempDebug);
        string tempScenario = SessionState.GetString(TempScenarioKey, string.Empty);
        if (!string.IsNullOrEmpty(tempScenario)) AssetDatabase.DeleteAsset(tempScenario);
        if (AssetDatabase.IsValidFolder(TempFolder) && Directory.GetFileSystemEntries(TempFolder).Length == 0)
            AssetDatabase.DeleteAsset(TempFolder);

        SessionState.SetBool(ActiveKey, false);
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.update -= Poll;
        Application.logMessageReceived -= OnLog;
        if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
        EditorApplication.Exit(code);
    }

    private static string ReadString(string[] args, string name, string fallback)
    {
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == name) return args[i + 1];
        return fallback;
    }

    private static int ReadInt(string[] args, string name, int fallback)
    {
        string text = ReadString(args, name, null);
        if (text == null) return fallback;
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)) throw new ArgumentException($"{name} is not an integer: {text}");
        return value;
    }

    private static float ReadFloat(string[] args, string name, float fallback)
    {
        string text = ReadString(args, name, null);
        if (text == null) return fallback;
        if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)) throw new ArgumentException($"{name} is not a number: {text}");
        return value;
    }
}
