using Cysharp.Threading.Tasks;
using UnityEngine;

namespace TheRavine.Base
{
    // Keep the prefab component and its three ordered service lists.
    public sealed class GameStateMachine : MonoBehaviour
    {
        [SerializeField] private GameObject help, ui;
        [SerializeField] private Canvas inventoryCanvas;

        [SerializeField, Min(1)] private int profileAdmissionCapacity = 128;
        [SerializeField, Min(1f)] private float profileAdmissionTimeout = 15f;
        [SerializeField, Min(0.1f)] private float profileAdmissionRate = 20f, profileAdmissionBurst = 40f;
        [SerializeField] private MonoBehaviour[] scriptsLoadedOnBootstrapState, scriptsLoadedOnInitialState, scriptsLoadedOnLoadingState;

        private readonly SceneSession session = new();

        public bool StartNetwork() =>
            NetworkConnectionManager.StartGameNetwork(profileAdmissionCapacity, profileAdmissionTimeout, profileAdmissionRate, profileAdmissionBurst);

        public async UniTask InitializeAsync()
        {
            if (GraphicsDeviceAvailability.HasDevice)
            {
                if (inventoryCanvas != null) inventoryCanvas.renderMode = RenderMode.WorldSpace;
                if (help != null) help.SetActive(false);
                if (ui != null) ui.SetActive(false);
            }
            if (await session.InitializeAsync(scriptsLoadedOnBootstrapState, scriptsLoadedOnInitialState, scriptsLoadedOnLoadingState, Report))
                BeginGame();
        }

        private static void Report(string message)
        {
            if (GraphicsDeviceAvailability.HasDevice) FaderOnTransit.Instance.SetLogs(message);
        }

        private void BeginGame()
        {
            if (!GraphicsDeviceAvailability.HasDevice) return;
            if (ui != null) ui.SetActive(true);
            if (help != null) help.SetActive(true);
            if (inventoryCanvas != null) inventoryCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            FaderOnTransit.Instance.FadeOut(null);
        }

        public void CancelInitialization() => session.Cancel();

        public UniTask ShutdownAsync() => session.ShutdownAsync();
    }
}
