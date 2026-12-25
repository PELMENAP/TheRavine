using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.Inventory;

// Keeps the boards in the world for the local player and opens the one it stands at.
public sealed class ColonyBoardLauncher : MonoBehaviour
{
    private const string KeyBinding = "<Keyboard>/j";
    private const float MessageSeconds = 2f;

    [SerializeField, Min(0.05f)] private float refreshSeconds = 0.25f;

    private InputAction _key;
    private PlayerEntity _player;
    private ColonyBoardPosts _posts;
    private HudMessage _message;
    private float _next;

    public static void Ensure()
    {
        if (FindAnyObjectByType<ColonyBoardLauncher>() != null) return;

        var root = new GameObject("ColonyBoardLauncher");
        DontDestroyOnLoad(root);
        root.AddComponent<ColonyBoardLauncher>();
    }

    private void Awake()
    {
        _key = new InputAction("ColonyBoard", InputActionType.Button, KeyBinding);
        _key.performed += OnKey;
        _key.Enable();
        ServiceLocator.Players.PlayerRegistered += OnPlayerRegistered;
        ServiceLocator.Players.PlayerUnregistered += OnPlayerUnregistered;

        var players = ServiceLocator.Players.GetAllPlayers();
        for (int i = 0; i < players.Count; i++) OnPlayerRegistered(players[i]);
    }

    private void OnDestroy()
    {
        Unbind();
        ServiceLocator.Players.PlayerRegistered -= OnPlayerRegistered;
        ServiceLocator.Players.PlayerUnregistered -= OnPlayerUnregistered;
        if (_key == null) return;
        _key.performed -= OnKey;
        _key.Dispose();
    }

    private void Update()
    {
        if (_player == null || Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + refreshSeconds;
        if (!_player.IsDisposed) _posts.Apply(_player, At());
    }

    private static void OnKey(InputAction.CallbackContext context) => ToggleLocal();

    public static void ToggleLocal()
    {
        var launcher = FindAnyObjectByType<ColonyBoardLauncher>();
        if (launcher != null) launcher.Toggle();
    }

    private void Toggle()
    {
        if (_player == null || _player.IsDisposed || !WindowTab.IsOnFor(HintAction.Board)) return;
        var open = FindAnyObjectByType<ColonyBoardPanel>();
        if ((open == null || !open.IsOpen) && !ColonyBoard.TryNearest(_player.BoardPlaces, At(), _player.BoardReach, out _))
        {
            if (!WindowPanel.AnyOpen && (!ServiceLocator.Services.TryGet(out ActionMapController input) || !input.IsGameplayActive)) return;
            _message.Show(ColonyBoardView.StateText(BoardState.Away), MessageSeconds);
            UISoundSystem.Instance?.PlayDeny();
            return;
        }
        ColonyBoardPanel.ToggleLocal();
    }

    private float2 At() => ((float3)_player.GetEntityComponent<TransformComponent>().GetEntityPosition()).xz;

    private void OnPlayerRegistered(AEntity registered)
    {
        if (_player != null || registered is not PlayerEntity player || player.IsDisposed) return;
        if (!WorldAuthority.TryGetLocalClientId(out ulong localId) || player.GetEntityComponent<MainComponent>()?.GetClientID() != localId) return;

        _player = player;
        _posts = new ColonyBoardPosts(KeyHints.Of(HintAction.Board).Keys);
        _message = new HudMessage();
    }

    private void OnPlayerUnregistered(AEntity unregistered)
    {
        if (ReferenceEquals(_player, unregistered)) Unbind();
    }

    private void Unbind()
    {
        _posts?.Dispose();
        _posts = null;
        _message?.Dispose();
        _message = null;
        _player = null;
    }
}
