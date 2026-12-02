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
    public const ushort ProtocolVersion = 1;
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

    public void Disconnect()
    {
        if (NetworkManager.Singleton != null)
        {
            NetworkManager.Singleton.Shutdown();
        }
    }

    private async UniTask<bool> StartNetworkModeAsync(Func<bool> startAction)
    {
        try
        {
            await sceneLoader.LoadScene(targetSceneIndex);

            await UniTask.Delay(1000);
            PrepareProtocol();
            return startAction.Invoke();
        }
        catch (Exception ex)
        {
            Debug.LogError($"Failed to start network mode: {ex.Message}");
            return false;
        }
    }
}