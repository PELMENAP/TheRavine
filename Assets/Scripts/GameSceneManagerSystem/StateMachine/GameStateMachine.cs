using Cysharp.Threading.Tasks;
using UnityEngine;

namespace TheRavine.Base
{
    public sealed class GameStateMachine : MonoBehaviour
    {
        [SerializeField, Min(1)] private int profileAdmissionCapacity = 128;
        [SerializeField, Min(1f)] private float profileAdmissionTimeout = 15f;
        [SerializeField, Min(0.1f)] private float profileAdmissionRate = 20f, profileAdmissionBurst = 40f;
        [SerializeField] private MonoBehaviour[] scriptsLoadedOnBootstrapState, scriptsLoadedOnInitialState, scriptsLoadedOnLoadingState;

        private readonly SceneSession session = new();

        public bool StartNetwork() =>
            NetworkConnectionManager.StartGameNetwork(profileAdmissionCapacity, profileAdmissionTimeout, profileAdmissionRate, profileAdmissionBurst);

        public async UniTask InitializeAsync()
        {
            if (await session.InitializeAsync(scriptsLoadedOnBootstrapState, scriptsLoadedOnInitialState, scriptsLoadedOnLoadingState, Report))
                BeginGame();
        }

        private int stage;

        private void Report(string message)
        {
            if (!GraphicsDeviceAvailability.HasDevice) return;
            FaderOnTransit.Instance.Stage(++stage);
            FaderOnTransit.Instance.SetLogs(message);
        }

        private void BeginGame()
        {
            if (!GraphicsDeviceAvailability.HasDevice) return;
            FaderOnTransit.Instance.Stage(3);
            FaderOnTransit.Instance.FadeOut(null);
        }

        public void CancelInitialization() => session.Cancel();

        public UniTask ShutdownAsync() => session.ShutdownAsync();
    }
}
