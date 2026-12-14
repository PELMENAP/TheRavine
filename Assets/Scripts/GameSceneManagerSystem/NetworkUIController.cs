using UnityEngine;
using UnityEngine.UI;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using System;
using System.Collections.Generic;

using TMPro;
using Cysharp.Threading.Tasks;
using TheRavine.Base;
public class NetworkUIController : MonoBehaviour
{
    [Header("Network Buttons")]
    [SerializeField] private Button hostButton;
    [SerializeField] private Button serverButton;
    [SerializeField] private Button clientButton;
    [SerializeField] private Button disconnectButton;

    [Header("IP Configuration")]
    [SerializeField] private TMP_InputField ipInputField;
    [SerializeField] private TextMeshProUGUI currentIPText;
    [SerializeField] private Button refreshIPButton;

    [Header("Settings")]
    [SerializeField] private int targetSceneIndex;
    [SerializeField] private UnityTransport transport;
    [SerializeField, Min(1)] private int profileAdmissionCapacity = 128;
    [SerializeField, Min(1f)] private float profileAdmissionTimeout = 15f;
    [SerializeField, Min(0.1f)] private float profileAdmissionRate = 20f, profileAdmissionBurst = 40f;

    private INetworkConnectionManager connectionManager;
    private INetworkTransportConfig transportConfig;
    private SceneLoader sceneLoader;
    private bool cancelRequested;

    private const double WorldListWaitSeconds = 15d;
    private readonly List<Action> eventUnsubscribers = new();

    private void Awake()
    {
        InitializeDependencies();
        SetupUI();
    }

    private void Start()
    {
        InitializeIPConfiguration();
        SubscribeToNetworkEvents();
        StartDedicatedFromCommandLine().Forget();
    }

    // "-ravineServer <world>": the world is named explicitly, loaded from the registry and only then is the server started. A
    // missing world or a failed load stops here with the reason; no other world is loaded or created in its place.
    private async UniTaskVoid StartDedicatedFromCommandLine()
    {
        DedicatedLaunchRequest request = DedicatedLaunchArgs.Read(Environment.GetCommandLineArgs(), out string world, out string error);
        if (request == DedicatedLaunchRequest.None) return;
        if (request == DedicatedLaunchRequest.Invalid)
        {
            Debug.LogError(error);
            return;
        }
        var token = this.GetCancellationTokenOnDestroy();
        try
        {
            double deadline = Time.unscaledTimeAsDouble + WorldListWaitSeconds;
            WorldRegistry registry = null;
            while (Time.unscaledTimeAsDouble < deadline &&
                   !(ServiceLocator.Services.TryGet(out registry) && registry.AvailableWorlds.Contains(world)))
                await UniTask.Yield(PlayerLoopTiming.Update, token);
            if (registry == null || !registry.AvailableWorlds.Contains(world))
            {
                Debug.LogError($"Dedicated server: world '{world}' does not exist. Nothing was started.");
                return;
            }
            if (!await registry.LoadWorldAsync(world) || registry.CurrentWorldId.CurrentValue != world)
            {
                Debug.LogError($"Dedicated server: world '{world}' did not load ({registry.LastLoadError ?? "see the log"}). Nothing was started.");
                return;
            }
            if (this == null) return;
            cancelRequested = false;
            SetButtonsInteractable(false);
            bool started = await connectionManager.StartServerAsync();
            if (!started)
            {
                if (this != null) SetButtonsInteractable(true);
                Debug.LogError($"Dedicated server: world '{world}' is loaded but the server did not start");
                return;
            }
            if (ServiceLocator.Services.TryGet(out AutosaveCoordinator autosave)) autosave.Start();
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void InitializeDependencies()
    {
        transportConfig = new NetworkTransportConfig(transport);
        sceneLoader = new SceneLoader();
        connectionManager = new NetworkConnectionManager(sceneLoader, targetSceneIndex, profileAdmissionCapacity, profileAdmissionTimeout, profileAdmissionRate, profileAdmissionBurst);
    }

    private void SetupUI()
    {
        hostButton?.onClick.AddListener(() => StartNetworkModeAsync(connectionManager.StartHostAsync).Forget());
        serverButton.onClick.AddListener(() => StartNetworkModeAsync(connectionManager.StartServerAsync).Forget());
        clientButton.onClick.AddListener(() => StartNetworkModeAsync(connectionManager.StartClientAsync).Forget());
        disconnectButton?.onClick.AddListener(OnDisconnectClicked);
        
        SetButtonsInteractable(true);

        ipInputField.onEndEdit.AddListener(OnIPInputChanged);
        refreshIPButton?.onClick.AddListener(RefreshLocalIP);
    }

    private void InitializeIPConfiguration()
    {
        RefreshLocalIP();
        ipInputField.text = transportConfig.IPAddress;
    }

    private void SubscribeToNetworkEvents()
    {
        if (NetworkManager.Singleton != null)
        {
            NetworkManager.Singleton.OnServerStarted += OnServerStarted;
            NetworkManager.Singleton.OnClientConnectedCallback += OnClientConnected;
            NetworkManager.Singleton.OnClientDisconnectCallback += OnClientDisconnected;

            eventUnsubscribers.Add(() => NetworkManager.Singleton.OnServerStarted -= OnServerStarted);
            eventUnsubscribers.Add(() => NetworkManager.Singleton.OnClientConnectedCallback -= OnClientConnected);
            eventUnsubscribers.Add(() => NetworkManager.Singleton.OnClientDisconnectCallback -= OnClientDisconnected);
        }
    }

    private async UniTask StartNetworkModeAsync(Func<UniTask<bool>> startAction)
    {
        cancelRequested = false;
        SetButtonsInteractable(false);

        bool success = await startAction.Invoke();
        if (this == null) return;

        if (!success)
        {
            if (cancelRequested) Debug.Log("Network start cancelled");
            else Debug.LogError("Failed to start network mode");
            SetButtonsInteractable(true);
        }
    }

    private void OnDisconnectClicked()
    {
        cancelRequested = true;
        connectionManager.Disconnect();
    }

    private void OnIPInputChanged(string newIP)
    {
        if (string.IsNullOrWhiteSpace(newIP))
            return;

        if (transportConfig.IsValidIP(newIP))
        {
            transportConfig.IPAddress = newIP;
            UpdateIPDisplay();
            Debug.Log($"IP address updated to: {newIP}");
        }
        else
        {
            Debug.LogWarning($"Invalid IP address: {newIP}");
            ipInputField.text = transportConfig.IPAddress;
        }
    }

    private void RefreshLocalIP()
    {
        try
        {
            string localIP = transportConfig.GetLocalIPAddress();
            transportConfig.IPAddress = localIP;
            UpdateIPDisplay();
        }
        catch (Exception ex)
        {
            Debug.LogError($"Failed to get local IP: {ex.Message}");
        }
    }

    private void UpdateIPDisplay()
    {
        if (currentIPText != null)
        {
            currentIPText.text = $"IP: {transportConfig.IPAddress}";
        }
    }

    private void OnServerStarted()
    {
        Debug.Log("Server started successfully");
        UpdateIPDisplay();
    }

    private void OnClientConnected(ulong clientId)
    {
        Debug.Log($"Client {clientId} connected");
    }

    private void OnClientDisconnected(ulong clientId)
    {
        Debug.Log($"Client {clientId} disconnected");
        if (clientId == NetworkManager.Singleton.LocalClientId)
        {
            SetButtonsInteractable(true);
        }
    }

    private void SetButtonsInteractable(bool interactable)
    {
        hostButton.interactable = interactable;
        serverButton.interactable = interactable;
        clientButton.interactable = interactable;
        disconnectButton.interactable = !interactable;
    }

    private void OnDestroy()
    {
        foreach (var unsubscriber in eventUnsubscribers)
        {
            try
            {
                unsubscriber?.Invoke();
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error unsubscribing from event: {ex.Message}");
            }
        }
        
        eventUnsubscribers.Clear();
    }
}