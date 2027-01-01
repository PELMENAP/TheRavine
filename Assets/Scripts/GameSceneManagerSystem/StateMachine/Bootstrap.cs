using System;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Cysharp.Threading.Tasks;
using Unity.Netcode;
using TheRavine.Generator;
using TheRavine.EntityControl;

namespace TheRavine.Base
{
    public class Bootstrap : MonoBehaviour
    {
        [SerializeField] private UniversalAdditionalCameraData _cameraData;
        private LaunchAttempt launch;
        [SerializeField] private GameStateMachine gameStateMachine;
#if UNITY_EDITOR || UNITY_ASSERTIONS || UNITY_ENABLE_CHECKS
        [SerializeField] private bool isTest;
#endif

        private bool _transitStarted;
        private readonly UniTaskCompletionSource stopped = new();
        private bool stopping, initializing, ready;
        [SerializeField, Min(1f)] private float startupTimeoutSeconds = 120f;

        private async UniTask WatchStartupAsync(bool registration)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + startupTimeoutSeconds;
            await UniTask.WaitUntil(() => stopping || _transitStarted || ready || registration && initializing ||
                Time.realtimeSinceStartupAsDouble >= deadline);
            if (stopping || _transitStarted || ready || registration && initializing) return;
            FailLaunch();
        }

        private void FailLaunch()
        {
            if (stopping || _transitStarted) return;
            if (ServiceLocator.Services.TryGet(out WorldRegistry registry))
                registry.ReportLoadError(Loc.Get(launch?.Kind == LaunchKind.Client
                    ? "menu.could_not_connect" : "worlds.could_not_enter_world"));
            AbandonLaunch();
        }

        private void Start()
        {
            if (ServiceLocator.Services.TryGet(out WorldRegistry world) && world.HasLoadedWorld) world.BeginScene();
            launch = LaunchGate.Owner;
            if (launch?.Cancelled == true)
            {
                AbandonLaunch();
                return;
            }
            try
            {
#if UNITY_EDITOR || UNITY_ASSERTIONS || UNITY_ENABLE_CHECKS
                if (Debug.isDebugBuild && isTest && !ServiceLocator.Services.TryGet(out RavineLogger _))
                    ServiceLocator.Register(new RavineLogger(null));
#endif

                bool started = gameStateMachine.StartNetwork();
                launch ??= LaunchGate.Owner;
                if (!started)
                {
                    FailLaunch();
                    return;
                }
#if UNITY_EDITOR || UNITY_ASSERTIONS || UNITY_ENABLE_CHECKS
                if (Debug.isDebugBuild && isTest)
                {
                    InitializeAsync().Forget();
                    return;
                }
#endif

                ServiceLocator.Players.PlayerRegistered += OnPlayerRegistered;
                var network = NetworkManager.Singleton;
                if (network != null && network.IsClient && ServiceLocator.Players.TryGetPlayerById(network.LocalClientId, out var local))
                    OnPlayerRegistered(local);
                else if (network != null && !network.IsClient && network.IsServer && ServiceLocator.Players.GetAllPlayers().Count > 0)
                    OnPlayerRegistered(ServiceLocator.Players.GetAllPlayers()[0]);
                else if (launch?.Kind != LaunchKind.Server) WatchStartupAsync(true).Forget();
            }
            catch (Exception ex)
            {
                launch ??= LaunchGate.Owner;
                Debug.LogError($"Bootstrap network startup failed: {ex}");
                FailLaunch();
            }
        }

        private async UniTask InitializeAsync()
        {
            if (initializing || stopping || _transitStarted) return;
            initializing = true;
            WatchStartupAsync(false).Forget();
            ServiceLocator.Players.PlayerRegistered -= OnPlayerRegistered;
            try
            {
                AddFaderCameraToStack();
                await gameStateMachine.InitializeAsync();
                if (stopping || _transitStarted) return;
                if (ServiceLocator.Services.TryGet(out EntityControl.EntitySystem entities)) entities.BeginGame();
                if (WorldAuthority.IsAuthority && ServiceLocator.Services.TryGet(out WorldRegistry registry) && registry.HasLoadedWorld)
                {
                    var manager = FindAnyObjectByType<EntityManager>();
                    if (manager != null)
                    {
                        await UniTask.WaitUntil(() => stopping || _transitStarted || manager == null ||
                            !manager.isActiveAndEnabled || manager.PopulationReady);
                        if (stopping || _transitStarted) return;
                        if (manager == null || !manager.PopulationReady || !registry.HasPopulationProvider)
                            throw new InvalidOperationException("Population startup failed");
                    }
                    registry.MarkSceneReady();
                    if (ServiceLocator.Services.TryGet(out AutosaveCoordinator autosave) && !autosave.IsEnabled)
                        autosave.Start();
                }
                ready = true;
                if (ServiceLocator.Services.TryGet(out WorldRegistry world) && world.StarterSavePending)
                {
                    if (await world.SaveCurrentWorldAsync()) RavineLog.Info("[UIInventory] Начальное состояние сохранено");
                    else if (Ready) GameInitializer.Instance?.ShowSaveFailure();
                }
            }
            catch (OperationCanceledException) when (stopping || _transitStarted) { }
            catch (Exception ex)
            {
                Debug.LogError($"Scene initialization failed: {ex}");
                FailLaunch();
            }
        }

        private void OnPlayerRegistered(AEntity player)
        {
            var network = NetworkManager.Singleton;
            if (_transitStarted || initializing || network == null || (!network.IsClient && !network.IsServer) ||
                (network.IsClient && player.GetEntityComponent<MainComponent>()?.GetClientID() != network.LocalClientId)) return;
            InitializeAsync().Forget();
        }

        private void AddFaderCameraToStack()
        {
            if (GraphicsDeviceAvailability.HasDevice) AddCameraToStack(FaderOnTransit.Instance.GetFaderCamera());
        }

        public void AddCameraToStack(Camera _cameraToAdd)
        {
            if (_cameraToAdd == null) return;
            var stack = _cameraData != null ? _cameraData.cameraStack : null;
            if (stack == null)
            {
                RavineLog.Warning("There is no camera data to add camera");
                return;
            }
            if (!stack.Contains(_cameraToAdd)) stack.Add(_cameraToAdd);
        }

        public void SwitchToMainMenu()
        {
            if (stopping || _transitStarted) return;
            if (!ready)
            {
                AbandonLaunch();
                return;
            }

            _transitStarted = true;
            SaveAndLeaveAsync(false).Forget();
        }

        public void AbandonLaunch()
        {
            if (stopping || _transitStarted) return;
            _transitStarted = true;
            launch ??= LaunchGate.Owner;
            LaunchGate.Cancel(launch);
            if (gameStateMachine != null) gameStateMachine.CancelInitialization();
            AddFaderCameraToStack();
            ReturnToMenuAsync().Forget();
        }

        private async UniTask ReturnToMenuAsync()
        {
            // A cancellation can arrive in Start, before the loader has finished activating this scene.
            await SceneLoader.WhenIdle;
            if (stopping || !ReferenceEquals(LaunchGate.Owner, launch)) return;
            await SceneLoader.LoadScene(0, ShutdownAsync);
        }

        private UniTaskCompletionSource<bool> leaving;
        private float? previousScale;
        public bool Ready => ready && !stopping && !_transitStarted;

        public UniTask<bool> PrepareQuitAsync()
        {
            if (leaving != null) return leaving.Task;
            if (!Ready) return UniTask.FromResult(true);
            _transitStarted = true;
            return SaveAndLeaveAsync(true);
        }

        private async UniTask<bool> SaveAndLeaveAsync(bool quit)
        {
            var result = leaving = new UniTaskCompletionSource<bool>();
            var entities = FindAnyObjectByType<EntityManager>();
            bool resume = entities != null && entities.enabled;
            bool saved = false;
            ServiceLocator.Services.TryGet(out WorldRegistry registry);
            try
            {
                if (resume) entities.enabled = false;
                previousScale = Time.timeScale;
                Time.timeScale = 0;
                if (registry != null && registry.HasLoadedWorld)
                {
                    if (ServiceLocator.Services.TryGet(out AutosaveCoordinator autosave))
                    {
                        registry.Exiting = true;
                        saved = await autosave.SaveForExitAsync();
                    }
                    else saved = WorldAuthority.IsRemoteClient || await registry.SaveCurrentWorldAsync();
                    if (saved) registry.SealScene();
                }
                else saved = true;
            }
            catch (Exception ex) { RavineLog.Error($"Exit checkpoint failed: {ex}"); }
            finally
            {
                if (!saved)
                {
                    if (registry != null) registry.Exiting = false;
                    RestoreTime();
                    if (!stopping && resume && entities != null) entities.enabled = true;
                    _transitStarted = false;
                    leaving = null;
                    if (!quit) FindAnyObjectByType<PauseUI>()?.ReportSaveFailure();
                }
                result.TrySetResult(saved);
            }
            if (saved && !quit && !stopping)
            {
                AddFaderCameraToStack();
                await ReturnToMenuAsync();
            }
            return saved;
        }

        private void RestoreTime()
        {
            if (previousScale.HasValue) Time.timeScale = previousScale.Value;
            previousScale = null;
        }

        private async UniTask ShutdownAsync()
        {
            if (stopping)
            {
                await stopped.Task;
                return;
            }
            stopping = true;
            if (leaving != null) await leaving.Task;
            RestoreTime();
            LaunchGate.Cancel(launch);
            if (gameStateMachine != null) gameStateMachine.CancelInitialization();
            try
            {
                await ReleaseServicesAsync();
            }
            finally
            {
                stopped.TrySetResult();
            }
        }

        private async UniTask ReleaseServicesAsync()
        {
            ServiceLocator.Players.PlayerRegistered -= OnPlayerRegistered;

            try { if (ServiceLocator.Services.TryGet(out AutosaveCoordinator autosave)) await autosave.EndSessionAsync(); }
            catch (Exception ex) { Debug.LogError($"Autosave shutdown failed: {ex}"); }
            EntityManager entities = FindAnyObjectByType<EntityManager>();
            if (entities != null)
            {
                entities.enabled = false;
                try { await entities.StopStartupAsync(); }
                catch (Exception ex) { Debug.LogError($"EntityManager startup failed: {ex}"); }
                RunStep(entities.CompletePending, "complete pending simulation");
                RunStep(entities.DropCarriedObjects, "drop carried objects");
            }

            RunStep(ReleaseWorldAudio, "world audio");
            try { if (gameStateMachine != null) await gameStateMachine.ShutdownAsync(); }
            catch (Exception ex) { Debug.LogError($"Scene shutdown failed: {ex}"); }
            if (entities != null) RunStep(entities.ReleaseServices, "entity services");
            try
            {
                NetworkConnectionManager.CancelPendingAdmission();
                var network = NetworkManager.Singleton;
                if (network != null)
                {
                    if (network.IsListening && !network.ShutdownInProgress) network.Shutdown();
                    if (network.ShutdownInProgress) await UniTask.WaitUntil(() => network == null || !network.ShutdownInProgress);
                    if (network != null)
                    {
                        network.ConnectionApprovalCallback = null;
                        network.NetworkConfig.ConnectionData = Array.Empty<byte>();
                    }
                }
            }
            catch (Exception ex) { Debug.LogError($"Network shutdown failed: {ex}"); }

            if (ServiceLocator.Services.TryGet(out WorldRegistry registry))
            {
                try { await registry.ReleaseSessionAsync(); }
                catch (Exception ex) { Debug.LogError($"World release failed: {ex}"); }
            }

            RunStep(ServiceLocator.ClearSession, "session services");
            if (GameInitializer.Instance != null) RunStep(GameInitializer.Instance.ReleaseWorld, "application bindings");
            SimulationClock.Reset();
            SeasonClock.Reset();
            SkyCover.Clear();
            TheRavine.ViewControl.ViewOrientation.ClearPivot();
        }

        private static void ReleaseWorldAudio() => TheRavine.SFX.Audio.WorldSoundDirector.Instance?.ReleaseWorld();

        private static void RunStep(Action step, string name)
        {
            try
            {
                step();
            }
            catch (Exception ex)
            {
                Debug.LogError($"Bootstrap.ReleaseServices: {name} failed: {ex}");
            }
        }

        private async UniTask ReleaseSceneAsync()
        {
            await ShutdownAsync();
            LaunchGate.ReleaseScene(launch);
        }

        private void OnDisable()
        {
            ReleaseSceneAsync().Forget();
        }
    }
}
