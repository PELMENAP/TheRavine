using System;
using UnityEngine;
using UnityEngine.UIElements;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using TheRavine.Base;
using Cysharp.Threading.Tasks;
using static UiKit;

public class NetworkUIController : MonoBehaviour
{
    [SerializeField] private int targetSceneIndex;
    [SerializeField] private UnityTransport transport;
    private NetworkConnectionManager connection;
    private NetworkTransportConfig config;
    private NetworkManager network;
    private VisualElement actions, navigation;
    private TextField ip, world;
    private Label status;
    private Button disconnect;
    private bool cancelled;

    public void Build(VisualElement parent, VisualElement nav)
    {
        network = NetworkManager.Singleton;
        if (transport == null && network != null) transport = network.GetComponent<UnityTransport>();
        if (network == null || transport == null)
        {
            TextKey(parent, "menu.network_transport_unavailable");
            return;
        }
        navigation = nav;
        connection = new NetworkConnectionManager(targetSceneIndex);
        config = new NetworkTransportConfig(transport);
        actions = Scroll(parent);
        TextKey(actions, "menu.server_address");
        var address = Box(actions, "ui-row");
        ip = UiKit.Input(address, 64);
        ip.value = config.IPAddress;
        PressKey(address, "menu.my_address", Refresh);
        PressKey(address, "menu.connect", () => StartMode(connection.StartClientAsync, false).Forget());
        TextKey(actions, "menu.saved_world_to_launch");
        world = UiKit.Input(actions, WorldRegistry.MaxWorldNameLength);
        var row = Box(actions, "ui-row");
        PressKey(row, "menu.host", () => StartMode(connection.StartHostAsync, true).Forget());
        PressKey(row, "menu.server", () => StartMode(connection.StartServerAsync, true).Forget());
        status = Text(parent, "", "ui-note");
        disconnect = PressKey(parent, "menu.disconnect", () =>
        {
            cancelled = true;
            connection.Disconnect();
        });
        Busy(false);
        network.OnClientDisconnectCallback += Disconnected;
        network.OnServerStarted += Started;
    }

    private void Refresh()
    {
        try { ip.value = config.GetLocalIPAddress(); }
        catch (Exception ex) { Set(status, ex.Message); }
    }

    private void Busy(bool busy)
    {
        actions.SetEnabled(!busy);
        navigation.SetEnabled(!busy);
        disconnect.SetEnabled(busy);
    }

    private async UniTask StartMode(Func<UniTask<bool>> start, bool local)
    {
        string address = ip.value.Trim();
        if (!config.IsValidIP(address))
        {
            Set(status, Loc.Get("menu.check_the_ip_address"));
            return;
        }
        cancelled = false;
        Busy(true);
        Set(status, Loc.Get("menu.connecting"));
        bool connected = false;
        try
        {
            config.IPAddress = address;
            if (local)
            {
                string id = world.value.Trim();
                var registry = ServiceLocator.GetService<WorldRegistry>();
                if (!WorldRegistry.IsValidWorldName(id) || !registry.AvailableWorlds.Contains(id) ||
                    !await registry.LoadWorldAsync(id) || registry.CurrentWorldId.CurrentValue != id)
                {
                    Set(status, Loc.Get("menu.enter_a_world_name_from_the"));
                    return;
                }
            }
            if (!cancelled && this != null) connected = await start();
            if (!connected) Set(status, cancelled ? Loc.Get("menu.connection_cancelled") : Loc.Get("menu.could_not_connect"));
        }
        catch (Exception ex) { Set(status, ex.Message); }
        finally { if (!connected) Busy(false); }
    }

    private void Started() => Set(status, Loc.Get("menu.server_started"));
    private void Disconnected(ulong id)
    {
        if (network != null && id == network.LocalClientId) Busy(false);
    }

    public void Release()
    {
        if (network == null) return;
        network.OnClientDisconnectCallback -= Disconnected;
        network.OnServerStarted -= Started;
        network = null;
    }

    private void OnDestroy() => Release();
}
