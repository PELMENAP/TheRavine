using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Rendering.Universal;
using Cysharp.Threading.Tasks;
using R3;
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
        private bool _servicesReleased;
        private bool _gameStarted;
        private void Start()
        {
            if (LaunchGate.Current?.Cancelled == true) return;
            sceneLoader = new SceneLoader();
            if (toMenuPauseButton != null) toMenuPauseButton.onClick.AddListener(SwitchToMainMenu);


            if (isTest)
            {
                if (!ServiceLocator.Services.TryGet(out RavineLogger logger))
                {
                    logger = new RavineLogger(null);
                    ServiceLocator.Register(logger);
                }
                gameStateMachine.Initialize(logger);
                gameStateMachine.StartGame();

                return;
            }
            else
            {
                gameStateMachine.Initialize(ServiceLocator.GetService<RavineLogger>());
            }


            ServiceLocator.Players.PlayerRegistered += OnPlayerRegistered;
            var network = NetworkManager.Singleton;
            if (network != null && network.IsClient &&
                ServiceLocator.Players.TryGetPlayerById(network.LocalClientId, out var localPlayer))
                OnPlayerRegistered(localPlayer);
            else if (network != null && network.IsServer && ServiceLocator.Players.GetAllPlayers().Count > 0)
                OnPlayerRegistered(ServiceLocator.Players.GetAllPlayers()[0]);
        }

        private void ContinueStartFirstPlayer()
        {
            AddFaderCameraToStack();

            gameStateMachine.StartGame();
        }

        private void OnPlayerRegistered(AEntity player)
        {
            var network = NetworkManager.Singleton;
            if (_transitStarted || _gameStarted || network == null || (!network.IsClient && !network.IsServer) ||
                (network.IsClient && player.GetEntityComponent<MainComponent>()?.GetClientID() != network.LocalClientId)) return;
            _gameStarted = true;
            ContinueStartFirstPlayer();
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
            if (_transitStarted || sceneLoader == null) return;

            _transitStarted = true;
            if (toMenuPauseButton != null) toMenuPauseButton.interactable = false;
            SaveAndLeaveAsync().Forget();
        }

        // The launch that loaded this scene was cancelled or its network did not start: nothing ran, so nothing is saved.
        public void AbandonLaunch()
        {
            if (_transitStarted) return;
            _transitStarted = true;
            sceneLoader ??= new SceneLoader();
            if (toMenuPauseButton != null) toMenuPauseButton.interactable = false;
            AddFaderCameraToStack();
            sceneLoader.LoadScene(0, () => ReleaseServices(restoreGlobalServices: true)).Forget();
        }

        private async UniTask SaveAndLeaveAsync()
        {
            var entities = FindAnyObjectByType<EntityManager>();
            bool resume = entities != null && entities.enabled;
            if (resume) entities.enabled = false;
            if (WorldAuthority.IsAuthority && ServiceLocator.Services.TryGet(out WorldRegistry registry) &&
                registry.HasLoadedWorld && !await registry.SaveCurrentWorldAsync())
            {
                if (resume) entities.enabled = true;
                _transitStarted = false;
                if (toMenuPauseButton != null) toMenuPauseButton.interactable = true;
                return;
            }
            AddFaderCameraToStack();
            sceneLoader.LoadScene(0, () => ReleaseServices(restoreGlobalServices: true)).Forget();
        }

        private void ReleaseServices(bool restoreGlobalServices)
        {
            if (_servicesReleased) return;
            _servicesReleased = true;
            ServiceLocator.Players.PlayerRegistered -= OnPlayerRegistered;

            EntityManager entities = FindAnyObjectByType<EntityManager>();
            if (entities != null)
            {
                entities.enabled = false;
                RunStep(entities.DropCarriedObjects, "drop carried objects");
            }

            RunStep(ReleaseWorldAudio, "world audio");
            RunStep(BreakUpSceneServices, "break up");
            if (entities != null) RunStep(entities.ReleaseServices, "entity services");
            RunStep(ShutdownNetwork, "network shutdown");
            RunStep(ServiceLocator.ClearAll, "clear services");
            if (restoreGlobalServices) RunStep(RestoreGlobalServices, "global services");
        }

        private static void ReleaseWorldAudio() => TheRavine.SFX.Audio.WorldSoundDirector.Instance?.ReleaseWorld();

        private void BreakUpSceneServices()
        {
            if (gameStateMachine != null) gameStateMachine.BreakUpServices();
        }

        private static void ShutdownNetwork()
        {
            NetworkConnectionManager.CancelPendingAdmission();
            if (NetworkManager.Singleton != null) NetworkManager.Singleton.Shutdown();
        }

        private static void RestoreGlobalServices()
        {
            if (GameInitializer.Instance != null) GameInitializer.Instance.InitializeServices();
        }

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
            ReleaseServices(restoreGlobalServices: false);
            LaunchGate.Reset();
            if (toMenuPauseButton != null) toMenuPauseButton.onClick.RemoveAllListeners();
        }
    }
}
