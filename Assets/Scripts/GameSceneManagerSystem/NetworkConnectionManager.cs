using UnityEngine;
using Unity.Netcode;
using System;
using TheRavine.Base;
using TheRavine.EntityControl;

using Cysharp.Threading.Tasks;
public sealed class NetworkConnectionManager
{
    public const ushort ProtocolVersion = 17;
    private static int challengeCapacity;
    private static float challengeLifetime;
    private static float admissionRate;
    private static float admissionBurst;
    private static RateBudget admissionBudget;
    private static NetworkConnectionManager activeClientAttempt;
    private readonly int targetSceneIndex;
    private NetworkManager clientNetwork;
    private bool awaitingChallenge;
    private LaunchAttempt ownedAttempt;

    public NetworkConnectionManager(int targetSceneIndex) => this.targetSceneIndex = targetSceneIndex;

    public static UniTask<bool> LaunchLocalAsync(int index) =>
        new NetworkConnectionManager(index).StartNetworkModeAsync(LaunchKind.Host, StartLocalHost);

    private static bool StartLocalHost() => NetworkManager.Singleton.StartHost();

    public UniTask<bool> StartHostAsync() => StartNetworkModeAsync(LaunchKind.Host, StartLocalHost);

    // A dedicated server refuses remote clients unless the world is already loaded from the menu.
    // The check runs before anything changes: no scene switch, no transport start.
    public static bool TryRequireLoadedWorld(out string error)
    {
        if (ServiceLocator.Services.TryGet(out WorldRegistry registry) && registry.HasLoadedWorld && !registry.IsLoading.CurrentValue)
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
        object selected = world.WorldSession;
        return await StartNetworkModeAsync(LaunchKind.Server, () =>
            ServiceLocator.Services.TryGet(out WorldRegistry current) && ReferenceEquals(current, world) &&
            !current.IsLoading.CurrentValue && current.OwnsSession(selected) && NetworkManager.Singleton.StartServer());
    }

    public UniTask<bool> StartClientAsync() => StartNetworkModeAsync(LaunchKind.Client, StartClientWithChallenge);

    private static void PrepareProtocol()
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

    public static bool StartGameNetwork(int capacity, float lifetime, float rate, float burst)
    {
        var network = NetworkManager.Singleton;
        var step = LaunchGate.Resolve(network != null, network != null && network.IsListening);
        if (step == LaunchStep.Nothing) return false;
        bool direct = step == LaunchStep.HostFallback;
        if (direct && !LaunchGate.TryBegin(LaunchKind.Host, StartLocalHost, out _)) return false;
        var attempt = LaunchGate.Current;
        if (network == null || network.IsListening || network.ShutdownInProgress)
        {
            attempt.Cancel();
            if (direct) LaunchGate.End(attempt, true);
            return false;
        }

        challengeCapacity = Math.Max(1, capacity);
        challengeLifetime = Mathf.Max(1f, lifetime);
        admissionRate = float.IsNaN(rate) || float.IsInfinity(rate) ? 0f : Mathf.Max(0f, rate);
        admissionBurst = float.IsNaN(burst) || float.IsInfinity(burst) ? 0f : Mathf.Max(0f, burst);
        PlayerAdmissionReservations.Clear();
        admissionBudget = default;
        PrepareProtocol();
        bool ran = attempt.TryStart();
        if (direct) LaunchGate.End(attempt, true);
        if (attempt.Failure != null) Debug.LogError($"Failed to start network mode: {attempt.Failure}");
        return ran && !attempt.Cancelled && attempt.Result == true;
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
        if (!OwnsClient(attempt)) return;
        string reason = clientNetwork.DisconnectReason;
        if (!PlayerAdmissionProtocol.TryReadChallengeReason(reason, out string world, out string legacy, out byte[] nonce))
        {
            ReturnToMenuFromGameScene();
            return;
        }
        byte[] token = null;
        byte[] proof = null;
        try
        {
            LocalProfileStatus status = LocalPlayerProfile.LoadForWorld(world, legacy, out Guid id, out token);
            if (status == LocalProfileStatus.Invalid)
            {
                ReturnToMenuFromGameScene();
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
            ReturnToMenuFromGameScene();
            Debug.LogError($"Failed to prepare player profile: {ex.Message}");
        }
        finally
        {
            if (token != null) Array.Clear(token, 0, token.Length);
            if (proof != null) Array.Clear(proof, 0, proof.Length);
            Array.Clear(nonce, 0, nonce.Length);
        }
    }

    private bool OwnsClient(LaunchAttempt attempt) =>
        attempt != null && !attempt.Cancelled && ReferenceEquals(activeClientAttempt, this) &&
        ReferenceEquals(attempt, ownedAttempt) && ReferenceEquals(LaunchGate.Owner, attempt);

    private async UniTask RetryClientAsync(NetworkManager network, byte[] request, LaunchAttempt attempt)
    {
        try
        {
            if (!OwnsClient(attempt)) return;
            double deadline = Time.unscaledTimeAsDouble + challengeLifetime;
            network.Shutdown();
            await UniTask.Yield();
            if (OwnsClient(attempt) && network != null && network.ShutdownInProgress)
                await UniTask.WaitUntil(() => !OwnsClient(attempt) || network == null ||
                    !network.ShutdownInProgress || Time.unscaledTimeAsDouble >= deadline);
            if (!OwnsClient(attempt)) return;
            if (network != null && !network.ShutdownInProgress && Time.unscaledTimeAsDouble < deadline)
            {
                network.NetworkConfig.ConnectionData = request;
                network.OnClientDisconnectCallback += OnClientDisconnected;
                if (network.StartClient()) return;
            }
            Debug.LogError("Failed to reconnect with player profile");
        }
        catch (Exception ex)
        {
            Debug.LogError($"Failed to reconnect with player profile: {ex.Message}");
        }
        if (OwnsClient(attempt)) ReturnToMenuFromGameScene();
    }

    private void OnClientDisconnected(ulong client)
    {
        if (OwnsClient(ownedAttempt) && clientNetwork != null && client == clientNetwork.LocalClientId)
            ReturnToMenuFromGameScene();
    }

    public static void CancelPendingAdmission()
    {
        var network = NetworkManager.Singleton;
        if (network != null) network.OnClientDisconnectCallback -= ReleaseReservation;
        var client = activeClientAttempt;
        activeClientAttempt = null;
        if (client != null)
        {
            client.ownedAttempt?.Cancel();
            client.awaitingChallenge = false;
            if (client.clientNetwork != null)
            {
                client.clientNetwork.OnClientDisconnectCallback -= client.OnChallengeDisconnect;
                client.clientNetwork.OnClientDisconnectCallback -= client.OnClientDisconnected;
            }
        }
        PlayerAdmissionReservations.Clear();
        admissionBudget = default;
    }

    public void Disconnect()
    {
        if (LaunchGate.Cancel(ownedAttempt)) ReturnToMenuFromGameScene();
    }

    private async UniTask<bool> StartNetworkModeAsync(LaunchKind kind, Func<bool> startAction)
    {
        if (targetSceneIndex <= 0 || SceneLoader.IsLoading || LaunchGate.Busy) return false;
        if (ServiceLocator.Services.TryGet(out WorldRegistry registry) &&
            (registry.IsLoading.CurrentValue || kind == LaunchKind.Client && registry.HasLoadedWorld)) return false;
        if (!LaunchGate.TryBegin(kind, startAction, out var attempt)) return false;
        ownedAttempt = attempt;
        bool activated = false;
        try
        {
            activated = await SceneLoader.LoadScene(targetSceneIndex, cancelled: () => attempt.Cancelled);
            if (!activated || !ReferenceEquals(attempt, LaunchGate.Current)) return false;

            var bootstrap = UnityEngine.Object.FindAnyObjectByType<Bootstrap>();
            if (bootstrap == null || !bootstrap.isActiveAndEnabled)
            {
                Debug.LogError("Loaded game scene has no active Bootstrap");
                attempt.Cancel();
                await SceneLoader.LoadScene(0);
                activated = false;
                return false;
            }

            // Start may run on either side of LoadSceneAsync completion; its result belongs to this exact request.
            return await attempt.Started && !attempt.Cancelled && ReferenceEquals(LaunchGate.Owner, attempt);
        }
        catch (Exception ex)
        {
            Debug.LogError($"Failed to start network mode: {ex}");
            if (activated) ReturnToMenuFromGameScene();
            LaunchGate.Cancel(attempt);
            return false;
        }
        finally
        {
            LaunchGate.End(attempt, activated);
            if (!activated && ReferenceEquals(ownedAttempt, attempt)) ownedAttempt = null;
        }
    }

    private void ReturnToMenuFromGameScene()
    {
        if (ownedAttempt == null || !ReferenceEquals(LaunchGate.Owner, ownedAttempt)) return;
        var bootstrap = UnityEngine.Object.FindAnyObjectByType<Bootstrap>();
        if (bootstrap == null) return;
        if (ownedAttempt.Kind == LaunchKind.Client && !ownedAttempt.Cancelled &&
            ServiceLocator.Services.TryGet(out WorldRegistry registry))
            registry.ReportLoadError(Loc.Get("menu.could_not_connect"));
        bootstrap.AbandonLaunch();
    }
}
