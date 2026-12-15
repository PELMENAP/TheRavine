using System;
using UnityEngine;
using UnityEngine.UI;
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
        private SceneLoader sceneLoader;
        [SerializeField] private GameStateMachine gameStateMachine;
        [SerializeField] private bool isTest;

        [SerializeField] private Button toMenuPauseButton;
        private bool _transitStarted;
        private readonly UniTaskCompletionSource stopped = new();
        private bool stopping, initializing;

        private void Start()
        {
            sceneLoader = new SceneLoader();
            if (toMenuPauseButton != null) toMenuPauseButton.onClick.AddListener(SwitchToMainMenu);
            if (LaunchGate.Current?.Cancelled == true) return;
            try
            {
                if (isTest && !ServiceLocator.Services.TryGet(out RavineLogger _))
                    ServiceLocator.Register(new RavineLogger(null));

                gameStateMachine.StartNetwork();
                if (isTest)
                {
                    InitializeAsync().Forget();
                    return;
                }

                ServiceLocator.Players.PlayerRegistered += OnPlayerRegistered;
                var network = NetworkManager.Singleton;
                if (network != null && network.IsClient && ServiceLocator.Players.TryGetPlayerById(network.LocalClientId, out var local))
                    OnPlayerRegistered(local);
                else if (network != null && network.IsServer && ServiceLocator.Players.GetAllPlayers().Count > 0)
                    OnPlayerRegistered(ServiceLocator.Players.GetAllPlayers()[0]);
            }
            catch (Exception ex)
            {
                Debug.LogError($"Bootstrap network startup failed: {ex}");
                AbandonLaunch();
            }
        }

        private async UniTask InitializeAsync()
        {
            if (initializing || stopping || _transitStarted) return;
            initializing = true;
            ServiceLocator.Players.PlayerRegistered -= OnPlayerRegistered;
            try
            {
                AddFaderCameraToStack();
                await gameStateMachine.InitializeAsync();
            }
            catch (OperationCanceledException) when (stopping) { }
            catch (Exception ex)
            {
                Debug.LogError($"Scene initialization failed: {ex}");
                AbandonLaunch();
            }
        }

        private void OnPlayerRegistered(AEntity player)
        {
            var network = NetworkManager.Singleton;
            if (_transitStarted || initializing || network == null || (!network.IsClient && !network.IsServer) ||
                (network.IsClient && player.GetEntityComponent<MainComponent>()?.GetClientID() != network.LocalClientId)) return;
            InitializeAsync().Forget();
        }

        // The fader is a screen overlay: without a graphics device (dedicated server) it is neither created nor needed to start.
        private void AddFaderCameraToStack()
        {
            if (GraphicsDeviceAvailability.HasDevice) AddCameraToStack(FaderOnTransit.Instance.GetFaderCamera());
        }

        public void AddCameraToStack(Camera _cameraToAdd)
        {
            try
            {
                if (!_cameraData.cameraStack.Contains(_cameraToAdd)) _cameraData.cameraStack.Add(_cameraToAdd);
            }
            catch
            {
                RavineLog.Warning("There is no camera data to add camera");
            }
        }

        public void SwitchToMainMenu()
        {
            if (stopping || _transitStarted || sceneLoader == null) return;

            _transitStarted = true;
            if (toMenuPauseButton != null) toMenuPauseButton.interactable = false;
            SaveAndLeaveAsync().Forget();
        }

        // The launch that loaded this scene was cancelled or its network did not start: nothing ran, so nothing is saved.
        public void AbandonLaunch()
        {
            if (stopping || _transitStarted) return;
            _transitStarted = true;
            sceneLoader ??= new SceneLoader();
            if (toMenuPauseButton != null) toMenuPauseButton.interactable = false;
            AddFaderCameraToStack();
            sceneLoader.LoadScene(0, ShutdownAsync).Forget();
        }

        private async UniTask SaveAndLeaveAsync()
        {
            var entities = FindAnyObjectByType<EntityManager>();
            bool resume = entities != null && entities.enabled;
            if (resume) entities.enabled = false;
            ServiceLocator.Services.TryGet(out AutosaveCoordinator autosave);
            bool restartAutosave = autosave != null && autosave.IsEnabled;
            if (restartAutosave) await autosave.StopAsync();
            if (stopping) return;
            if (WorldAuthority.IsAuthority && ServiceLocator.Services.TryGet(out WorldRegistry registry) &&
                registry.HasLoadedWorld && !await registry.SaveCurrentWorldAsync())
            {
                if (stopping) return;
                if (resume && entities != null) entities.enabled = true;
                if (restartAutosave) autosave.Start();
                _transitStarted = false;
                if (toMenuPauseButton != null) toMenuPauseButton.interactable = true;
                return;
            }
            if (stopping) return;
            AddFaderCameraToStack();
            await sceneLoader.LoadScene(0, ShutdownAsync);
        }

        private async UniTask ShutdownAsync()
        {
            if (stopping)
            {
                await stopped.Task;
                return;
            }
            stopping = true;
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

            if (ServiceLocator.Services.TryGet(out AutosaveCoordinator autosave)) await autosave.EndSessionAsync();
            EntityManager entities = FindAnyObjectByType<EntityManager>();
            if (entities != null)
            {
                entities.enabled = false;
                try { await entities.StopStartupAsync(); }
                catch (Exception ex) { Debug.LogError($"EntityManager startup failed: {ex}"); }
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
                    network.Shutdown();
                    await UniTask.WaitUntil(() => network == null || !network.ShutdownInProgress);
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

        private void OnDisable()
        {
            ShutdownAsync().Forget();
            LaunchGate.Reset();
            if (toMenuPauseButton != null) toMenuPauseButton.onClick.RemoveListener(SwitchToMainMenu);
        }
    }
}
