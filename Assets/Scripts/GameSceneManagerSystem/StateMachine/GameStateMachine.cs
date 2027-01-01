using System.Threading;
using Cysharp.Threading.Tasks;
using TheRavine.EntityControl;
using Unity.Netcode;
using UnityEngine;

namespace TheRavine.Base
{
    public sealed class GameStateMachine : MonoBehaviour
    {
        [SerializeField, Min(1)] private int profileAdmissionCapacity = 128;
        [SerializeField, Min(1f)] private float profileAdmissionTimeout = 15f;
        [SerializeField, Min(0.1f)] private float profileAdmissionRate = 20f, profileAdmissionBurst = 40f;
        [SerializeField, Min(1f)] private float playerReadyTimeout = 15f;
        [SerializeField] private MonoBehaviour[] scriptsLoadedOnBootstrapState, scriptsLoadedOnInitialState, scriptsLoadedOnLoadingState;

        private readonly SceneSession session = new();
        private bool cancelled;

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
            FadeOutWhenPlayerReadyAsync(destroyCancellationToken).Forget();
        }

        private async UniTaskVoid FadeOutWhenPlayerReadyAsync(CancellationToken token)
        {
            float deadline = Time.unscaledTime + playerReadyTimeout;
            while (!cancelled && !token.IsCancellationRequested && Time.unscaledTime < deadline)
            {
                if (LocalPlayerStartedFallingOrLanded()) break;
                if (await UniTask.Yield(PlayerLoopTiming.Update, token).SuppressCancellationThrow()) return;
            }
            if (cancelled || token.IsCancellationRequested || !GraphicsDeviceAvailability.HasDevice) return;

            var fader = FaderOnTransit.Instance;
            if (fader.IsFading)
            {
                if (await UniTask.WaitUntil(() => cancelled || fader == null || !fader.IsFading || Time.unscaledTime >= deadline, cancellationToken: token)
                    .SuppressCancellationThrow()) return;
                if (cancelled || fader == null) return;
            }
            fader.Stage(3);
            fader.FadeOut(null);
        }

        private static bool LocalPlayerStartedFallingOrLanded()
        {
            var network = NetworkManager.Singleton;
            if (network == null || !ServiceLocator.Players.TryGetPlayerById(network.LocalClientId, out var entity))
                return false;
            return entity is PlayerEntity player && player.HasStartedFallingOrLanded;
        }

        public void CancelInitialization()
        {
            cancelled = true;
            session.Cancel();
        }

        public UniTask ShutdownAsync() => session.ShutdownAsync();
    }
}
