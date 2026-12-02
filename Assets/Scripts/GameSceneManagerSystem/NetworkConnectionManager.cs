using UnityEngine;
using Unity.Netcode;
using System;
using TheRavine.Base;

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
    public const ushort ProtocolVersion = 3;
    private static int challengeCapacity;
    private static float challengeLifetime;
    private static Func<bool> pendingStart;
    private static bool? pendingResult;
    private static NetworkConnectionManager activeClientAttempt;
    private readonly SceneLoader sceneLoader;
    private readonly int targetSceneIndex;
    private readonly int admissionCapacity;
    private readonly float admissionTimeout;
    private NetworkManager clientNetwork;
    private bool awaitingChallenge;
    private bool cancelled;

    public NetworkConnectionManager(SceneLoader sceneLoader, int targetSceneIndex, int admissionCapacity, float admissionTimeout)
    {
        this.sceneLoader = sceneLoader ?? throw new ArgumentNullException(nameof(sceneLoader));
        this.targetSceneIndex = targetSceneIndex;
        this.admissionCapacity = admissionCapacity;
        this.admissionTimeout = admissionTimeout;
    }

    public async UniTask<bool> StartHostAsync()
    {
        return await StartNetworkModeAsync(() => NetworkManager.Singleton.StartHost());
    }

    public async UniTask<bool> StartServerAsync()
    {
        return await StartNetworkModeAsync(() => NetworkManager.Singleton.StartServer());
    }

    public async UniTask<bool> StartClientAsync()
    {
        return await StartNetworkModeAsync(StartClientWithChallenge);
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
        if (!ServiceLocator.Services.TryGet(out WorldRegistry registry) || !registry.HasLoadedWorld) return;
        try
        {
            PlayerProfileSessions sessions = registry.ProfilesForCurrentWorld();
            if (sessions == null) return;
            byte[] data = request.Payload;
            double now = Time.unscaledTimeAsDouble;
            if (data != null && data.Length == 1 && data[0] == 0)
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

    public static void StartGameNetwork(int capacity, float lifetime)
    {
        challengeCapacity = Math.Max(1, capacity);
        challengeLifetime = Mathf.Max(1f, lifetime);
        PrepareProtocol();
        if (pendingStart != null)
        {
            if (pendingResult.HasValue) return;
            PlayerAdmissionReservations.Clear();
            try { pendingResult = pendingStart(); }
            catch (Exception ex)
            {
                pendingResult = false;
                Debug.LogError($"Failed to start network mode: {ex.Message}");
            }
            return;
        }
        if (NetworkManager.Singleton != null && !NetworkManager.Singleton.IsListening)
        {
            PlayerAdmissionReservations.Clear();
            NetworkManager.Singleton.StartHost();
        }
    }

    private bool StartClientWithChallenge()
    {
        clientNetwork = NetworkManager.Singleton;
        if (clientNetwork == null) return false;
        cancelled = false;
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
        awaitingChallenge = false;
        clientNetwork.OnClientDisconnectCallback -= OnChallengeDisconnect;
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
            RetryClientAsync(clientNetwork, request).Forget();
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

    private async UniTaskVoid RetryClientAsync(NetworkManager network, byte[] request)
    {
        try
        {
            double deadline = Time.unscaledTimeAsDouble + challengeLifetime;
            network.Shutdown();
            await UniTask.Yield();
            while (network != null && network.ShutdownInProgress && !cancelled && Time.unscaledTimeAsDouble < deadline) await UniTask.Yield();
            if (cancelled || network == null || network.ShutdownInProgress || Time.unscaledTimeAsDouble >= deadline) return;
            network.NetworkConfig.ConnectionData = request;
            if (!network.StartClient()) Debug.LogError("Failed to reconnect with player profile");
        }
        catch (Exception ex)
        {
            Debug.LogError($"Failed to reconnect with player profile: {ex.Message}");
        }
        finally
        {
            if (ReferenceEquals(activeClientAttempt, this)) activeClientAttempt = null;
        }
    }

    public static void CancelPendingAdmission()
    {
        if (activeClientAttempt == null) return;
        activeClientAttempt.cancelled = true;
        activeClientAttempt.awaitingChallenge = false;
        if (activeClientAttempt.clientNetwork != null)
            activeClientAttempt.clientNetwork.OnClientDisconnectCallback -= activeClientAttempt.OnChallengeDisconnect;
        activeClientAttempt = null;
    }

    public void Disconnect()
    {
        cancelled = true;
        awaitingChallenge = false;
        if (clientNetwork != null) clientNetwork.OnClientDisconnectCallback -= OnChallengeDisconnect;
        if (ReferenceEquals(activeClientAttempt, this)) activeClientAttempt = null;
        if (NetworkManager.Singleton != null) NetworkManager.Singleton.Shutdown();
    }

    private async UniTask<bool> StartNetworkModeAsync(Func<bool> startAction)
    {
        if (pendingStart != null) return false;
        pendingStart = startAction;
        pendingResult = null;
        try
        {
            await sceneLoader.LoadScene(targetSceneIndex);
            await UniTask.Yield();
            if (!pendingResult.HasValue) StartGameNetwork(admissionCapacity, admissionTimeout);
            return pendingResult == true;
        }
        catch (Exception ex)
        {
            Debug.LogError($"Failed to start network mode: {ex.Message}");
            return false;
        }
        finally
        {
            pendingStart = null;
            pendingResult = null;
        }
    }
}