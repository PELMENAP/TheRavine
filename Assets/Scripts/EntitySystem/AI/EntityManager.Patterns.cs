using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.EntitySystem.Entities;
using Unity.Profiling;
using UnityEngine;

public partial class EntityManager
{
    [Header("Colony emblems")]
    [SerializeField, Min(0f)] private float emblemRange = 80f;
    [SerializeField, Min(0f)] private float emblemHeight = 0.2f;
    [SerializeField, Min(0f)] private float emblemSize = 0.86f;

    private ColonyPatternRenderer _patterns;
    private static readonly ProfilerMarker PatternMarker = new("EntityManager.DrawColonyPatterns");

    private void LateUpdate()
    {
        if (session == null || !GraphicsDeviceAvailability.HasDevice || !SystemInfo.supportsInstancing) return;
        Camera camera = Camera.main;
        if (camera == null) return;
        using var scope = PatternMarker.Auto();
        _patterns ??= new ColonyPatternRenderer();
        if (!_patterns.Begin(camera, emblemHeight, emblemSize, emblemRange)) return;

        if (WorldAuthority.IsAuthority)
        {
            for (int i = 0; i < _entities.Count; i++)
            {
                var e = _entities[i];
                if (e.IsDisposed || e.IsDeathPending || e.VisualCulling is not { IsVisible: true } ||
                    e.Colony == null || e.Colony.IsWild) continue;
                _patterns.Body(_motion.PositionOf(e.ManagerIndex), e.Colony.PatternCode);
            }
        }
        else _puppets?.DrawPatterns(_patterns);

        var players = ServiceLocator.Players.GetAllPlayers();
        for (int i = 0; i < players.Count; i++)
            if (players[i] is PlayerEntity player && !player.IsDisposed) player.DrawPattern(_patterns);

        var local = PlayerUiInput.Local();
        if (_map != null && local != null && !local.IsDisposed) _patterns.Places(_map, local.BoardPlaces);
        _caravanViews?.DrawPatterns(_patterns);
        _patterns.Flush();
    }
}
