using UnityEngine;
using Unity.Netcode;
using System;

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
    public const ushort ProtocolVersion = 2;
    private static Func<bool> pendingStart;
    private static bool? pendingResult;
    private readonly SceneLoader sceneLoader;
    private readonly int targetSceneIndex;

    public NetworkConnectionManager(SceneLoader sceneLoader, int targetSceneIndex)
    {
        this.sceneLoader = sceneLoader ?? throw new ArgumentNullException(nameof(sceneLoader));
        this.targetSceneIndex = targetSceneIndex;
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
        return await StartNetworkModeAsync(() => NetworkManager.Singleton.StartClient());
    }

    public static void PrepareProtocol()
    {
        if (NetworkManager.Singleton != null)
            NetworkManager.Singleton.NetworkConfig.ProtocolVersion = ProtocolVersion;
    }

    public static void StartGameNetwork()
    {
        PrepareProtocol();
        if (pendingStart != null)
        {
            if (pendingResult.HasValue) return;
            try { pendingResult = pendingStart(); }
            catch (Exception ex)
            {
                pendingResult = false;
                Debug.LogError($"Failed to start network mode: {ex.Message}");
            }
            return;
        }
        if (NetworkManager.Singleton != null && !NetworkManager.Singleton.IsListening)
            NetworkManager.Singleton.StartHost();
    }

    public void Disconnect()
    {
        if (NetworkManager.Singleton != null)
        {
            NetworkManager.Singleton.Shutdown();
        }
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
            if (!pendingResult.HasValue) StartGameNetwork();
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