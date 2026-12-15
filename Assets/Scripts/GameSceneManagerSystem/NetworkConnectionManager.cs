using UnityEngine;
using UnityEngine.SceneManagement;
using Unity.Netcode;
using System;
using TheRavine.Base;
using TheRavine.EntityControl;

using Cysharp.Threading.Tasks;
public interface INetworkConnectionManager
{
    UniTask<bool> StartHostAsync();
    UniTask<bool> StartServerAsync();
    UniTask<bool> StartClientAsync();
    void Disconnect();
}
public class NetworkConnectionManager : INetworkConnectionManager
{
    public const ushort ProtocolVersion = 7;
    private static int challengeCapacity;
    private static float challengeLifetime;
    private static float admissionRate;
    private static float admissionBurst;
    private static RateBudget admissionBudget;
    private static NetworkConnectionManager activeClientAttempt;
    private readonly SceneLoader sceneLoader;
    private readonly int targetSceneIndex;
    private readonly int admissionCapacity;
    private readonly float admissionTimeout;
    private readonly float admissionRequestRate;
    private readonly float admissionRequestBurst;
    private NetworkManager clientNetwork;
    private bool awaitingChallenge;
    private LaunchAttempt ownedAttempt;

    // The command-line launch uses the game scene's admission settings in GameStateMachine.Initialize.
    public NetworkConnectionManager(SceneLoader sceneLoader, int targetSceneIndex)
    {
        this.sceneLoader = sceneLoader ?? throw new ArgumentNullException(nameof(sceneLoader));
        this.targetSceneIndex = targetSceneIndex;
    }

    public NetworkConnectionManager(SceneLoader sceneLoader, int targetSceneIndex, int admissionCapacity, float admissionTimeout,
        float admissionRequestRate, float admissionRequestBurst) : this(sceneLoader, targetSceneIndex)
    {
        this.admissionCapacity = admissionCapacity;
        this.admissionTimeout = admissionTimeout;
        this.admissionRequestRate = admissionRequestRate;
        this.admissionRequestBurst = admissionRequestBurst;
    }

    public async UniTask<bool> StartHostAsync()
    {
        if (LaunchGate.Busy) return false;
        return await StartNetworkModeAsync(LaunchKind.Host, () => NetworkManager.Singleton.StartHost());
    }

    // A dedicated server has no player to choose a world and refuses every remote client without one (ApproveConnection), so the
    // world must already be loaded from the menu. The check runs before anything changes: no scene switch, no transport start.
    public static bool TryRequireLoadedWorld(out string error)
    {
        if (ServiceLocator.Services.TryGet(out WorldRegistry registry) && registry.HasLoadedWorld)
        {
            error = null;
            return true;
        }
        error = "Create a world in the menu, then launch with -ravineServer <world>. Nothing was started.";
        return false;
    }

    public async UniTask<bool> StartServerAsync()
    {
        if (LaunchGate.Busy) return false;
        if (!TryRequireLoadedWorld(out string error))
        {
            Debug.LogError(error);
            return false;
        }
        var world = ServiceLocator.GetService<WorldRegistry>();
        string selected = world.CurrentWorldId.CurrentValue;
        bool started = await StartNetworkModeAsync(LaunchKind.Server, () =>
            ServiceLocator.Services.TryGet(out WorldRegistry current) && ReferenceEquals(current, world) &&
            current.HasLoadedWorld && current.CurrentWorldId.CurrentValue == selected && NetworkManager.Singleton.StartServer());
        if (started && ServiceLocator.Services.TryGet(out AutosaveCoordinator autosave) && !autosave.IsEnabled) autosave.Start();
        return started;
    }

    public async UniTask<bool> StartClientAsync()
    {
        if (LaunchGate.Busy) return false;
        return await StartNetworkModeAsync(LaunchKind.Client, StartClientWithChallenge);
    }

    public static void PrepareProtocol()
    {
        NetworkManager network = NetworkManager.Singleton;
        if (network == null) return;
        network.NetworkConfig.ProtocolVersion = ProtocolVersion;
        network.NetworkConfig.ConnectionApproval = true;
        network.ConnectionApprovalCallback = ApproveConnection;
        network.OnClientDisconnectCallback -= ReleaseReservation;
        network.OnClientDisconnectCallback += ReleaseReservation;
    }

    private static void ReleaseReservation(ulong client) => PlayerAdmissionReservations.Release(client);

    private static void ApproveConnection(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
    {
        response.Approved = false;
        response.CreatePlayerObject = false;
        response.Pending = false;
        if (request.ClientNetworkId == NetworkManager.ServerClientId)
        {
            response.Approved = true;
            response.CreatePlayerObject = true;
            return;
        }
        byte[] data = request.Payload;
        if (data == null || !((data.Length == 1 && data[0] == 0) ||
            (data.Length == PlayerAdmissionProtocol.RequestBytes && data[0] == 1))) return;
        double now = Time.unscaledTimeAsDouble;
        if (!admissionBudget.TryConsume(now, admissionRate, admissionBurst)) return;
        if (!ServiceLocator.Services.TryGet(out WorldRegistry registry) || !registry.HasLoadedWorld) return;
        try
        {
            PlayerProfileSessions sessions = registry.ProfilesForCurrentWorld();
            if (sessions == null) return;
            if (data.Length == 1)
            {
                if (!sessions.TryCreateChallenge(now, challengeLifetime, challengeCapacity, out byte[] nonce)) return;
                WorldState world = registry.GetCurrentState();
                response.Reason = PlayerAdmissionProtocol.CreateChallengeReason(world.worldIdentity, world.legacyProfileWorldId, nonce);
                return;
            }
            if (!PlayerAdmissionProtocol.TryReadRequest(data, out byte[] challenge, out Guid id, out byte[] proof)) return;
            try
            {
                if (id == Guid.Empty)
                {
                    int any = 0;
                    for (int i = 0; i < proof.Length; i++) any |= proof[i];
                    response.Approved = any == 0 && sessions.ConsumeChallenge(challenge, now);
                }
                else response.Approved = PlayerAdmissionReservations.TryReserve(request.ClientNetworkId, sessions, id, challenge, proof, now);
                response.CreatePlayerObject = response.Approved;
            }
            finally
            {
                Array.Clear(challenge, 0, challenge.Length);
                Array.Clear(proof, 0, proof.Length);
            }
        }
        catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidOperationException)
        {
            response.Approved = false;
            response.CreatePlayerObject = false;
        }
    }

    public static void StartGameNetwork(int capacity, float lifetime, float rate, float burst)
    {
        challengeCapacity = Math.Max(1, capacity);
        challengeLifetime = Mathf.Max(1f, lifetime);
        admissionRate = float.IsNaN(rate) || float.IsInfinity(rate) ? 0f : Mathf.Max(0f, rate);
        admissionBurst = float.IsNaN(burst) || float.IsInfinity(burst) ? 0f : Mathf.Max(0f, burst);
        PrepareProtocol();
        NetworkManager network = NetworkManager.Singleton;
        switch (LaunchGate.Resolve(network != null, network != null && network.IsListening))
        {
            case LaunchStep.RunAttempt:
                PlayerAdmissionReservations.Clear();
                admissionBudget = default;
                LaunchAttempt attempt = LaunchGate.Current;
                if (attempt.TryStart() && attempt.Failure != null) Debug.LogError($"Failed to start network mode: {attempt.Failure.Message}");
                break;
            case LaunchStep.HostFallback:
                WorldAuthority.SetReplicaSession(false);
                PlayerAdmissionReservations.Clear();
                admissionBudget = default;
                network.StartHost();
                break;
        }
    }

    private bool StartClientWithChallenge()
    {
        clientNetwork = NetworkManager.Singleton;
        if (clientNetwork == null) return false;
        if (ownedAttempt == null || ownedAttempt.Cancelled || !ReferenceEquals(ownedAttempt, LaunchGate.Current)) return false;
        awaitingChallenge = true;
        activeClientAttempt = this;
        clientNetwork.NetworkConfig.ConnectionData = new byte[] { 0 };
        clientNetwork.OnClientDisconnectCallback -= OnChallengeDisconnect;
        clientNetwork.OnClientDisconnectCallback += OnChallengeDisconnect;
        if (clientNetwork.StartClient()) return true;
        awaitingChallenge = false;
        clientNetwork.OnClientDisconnectCallback -= OnChallengeDisconnect;
        if (ReferenceEquals(activeClientAttempt, this)) activeClientAttempt = null;
        return false;
    }

    private void OnChallengeDisconnect(ulong client)
    {
        if (!awaitingChallenge || clientNetwork == null) return;
        LaunchAttempt attempt = ownedAttempt;
        awaitingChallenge = false;
        clientNetwork.OnClientDisconnectCallback -= OnChallengeDisconnect;
        if (attempt == null || attempt.Cancelled)
        {
            if (ReferenceEquals(activeClientAttempt, this)) activeClientAttempt = null;
            return;
        }
        string reason = clientNetwork.DisconnectReason;
        if (!PlayerAdmissionProtocol.TryReadChallengeReason(reason, out string world, out string legacy, out byte[] nonce))
        {
            if (ReferenceEquals(activeClientAttempt, this)) activeClientAttempt = null;
            return;
        }
        byte[] token = null;
        byte[] proof = null;
        try
        {
            LocalProfileStatus status = LocalPlayerProfile.LoadForWorld(world, legacy, out Guid id, out token);
            if (status == LocalProfileStatus.Invalid)
            {
                if (ReferenceEquals(activeClientAttempt, this)) activeClientAttempt = null;
                return;
            }
            proof = status == LocalProfileStatus.Valid ? PlayerProfileStore.CreateProof(token, nonce) : new byte[PlayerProfileStore.TokenBytes];
            byte[] request = PlayerAdmissionProtocol.CreateRequest(nonce, id, proof);
            PlayerAdmissionReservations.ClientWorldId = world;
            PlayerAdmissionReservations.ClientLegacyWorldId = legacy;
            RetryClientAsync(clientNetwork, request, attempt).Forget();
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(activeClientAttempt, this)) activeClientAttempt = null;
            Debug.LogError($"Failed to prepare player profile: {ex.Message}");
        }
        finally
        {
            if (token != null) Array.Clear(token, 0, token.Length);
            if (proof != null) Array.Clear(proof, 0, proof.Length);
            Array.Clear(nonce, 0, nonce.Length);
        }
    }

    // The retry reads the flag of the attempt that began it: a later attempt of the same manager has its own flag and cannot
    // revive a retry that was cancelled.
    private async UniTask RetryClientAsync(NetworkManager network, byte[] request, LaunchAttempt attempt)
    {
        try
        {
            double deadline = Time.unscaledTimeAsDouble + challengeLifetime;
            if (attempt.Cancelled) return;
            network.Shutdown();
            await UniTask.Yield();
            while (network != null && network.ShutdownInProgress && !attempt.Cancelled && Time.unscaledTimeAsDouble < deadline) await UniTask.Yield();
            if (attempt.Cancelled || !ReferenceEquals(ownedAttempt, attempt) || network == null || network.ShutdownInProgress || Time.unscaledTimeAsDouble >= deadline) return;
            network.NetworkConfig.ConnectionData = request;
            if (!network.StartClient()) Debug.LogError("Failed to reconnect with player profile");
        }
        catch (Exception ex)
        {
            Debug.LogError($"Failed to reconnect with player profile: {ex.Message}");
        }
        finally
        {
            if (ReferenceEquals(activeClientAttempt, this) && ReferenceEquals(ownedAttempt, attempt)) activeClientAttempt = null;
        }
    }

    public static void CancelPendingAdmission()
    {
        if (activeClientAttempt != null)
        {
            activeClientAttempt.ownedAttempt?.Cancel();
            activeClientAttempt.awaitingChallenge = false;
            if (activeClientAttempt.clientNetwork != null)
                activeClientAttempt.clientNetwork.OnClientDisconnectCallback -= activeClientAttempt.OnChallengeDisconnect;
            activeClientAttempt = null;
        }
        PlayerAdmissionReservations.Clear();
    }

    public void Disconnect()
    {
        if (!LaunchGate.Cancel(ownedAttempt)) return;
        CancelPendingAdmission();
        if (NetworkManager.Singleton != null) NetworkManager.Singleton.Shutdown();
    }

    // The attempt owns the request from the button press to the first network start. A Disconnect pressed on the way withdraws
    // the scene switch while the screen fades; once the scene is loading it cannot be taken back, so the game scene that comes up
    // finds a cancelled attempt, starts no network and the menu is restored from it.
    private async UniTask<bool> StartNetworkModeAsync(LaunchKind kind, Func<bool> startAction)
    {
        if (ServiceLocator.Services.TryGet(out SceneLaunchService scenes) && !scenes.CanLaunch) return false;
        if (!LaunchGate.TryBegin(kind, startAction, out LaunchAttempt attempt)) return false;
        ownedAttempt = attempt;
        try
        {
            if (!await sceneLoader.LoadScene(targetSceneIndex, null, () => attempt.Cancelled)) return false;
            await UniTask.NextFrame();
            if (!ReferenceEquals(attempt, LaunchGate.Current)) return false;
            if (admissionCapacity > 0 && InGameScene && !attempt.Cancelled && !attempt.Result.HasValue)
                StartGameNetwork(admissionCapacity, admissionTimeout, admissionRequestRate, admissionRequestBurst);
            if (attempt.Cancelled || attempt.Result != true)
            {
                ReturnToMenuFromGameScene();
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            Debug.LogError($"Failed to start network mode: {ex.Message}");
            return false;
        }
        finally
        {
            LaunchGate.End(attempt, InGameScene);
            if (!InGameScene && ReferenceEquals(ownedAttempt, attempt)) ownedAttempt = null;
        }
    }

    private bool InGameScene => SceneManager.GetActiveScene().buildIndex == targetSceneIndex;

    // A game scene that came up without a network has nothing to run. Its own teardown ends the replica flag and the services.
    private void ReturnToMenuFromGameScene()
    {
        if (!InGameScene) return;
        Bootstrap bootstrap = UnityEngine.Object.FindAnyObjectByType<Bootstrap>();
        if (bootstrap != null) bootstrap.AbandonLaunch();
        else Debug.LogError("Game scene started without a network and has no Bootstrap to leave through");
    }
}
