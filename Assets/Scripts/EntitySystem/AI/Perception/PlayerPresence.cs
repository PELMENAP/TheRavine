using System;
using Unity.Mathematics;
using UnityEngine;

using TheRavine.EntityControl;
using TheRavine.Generator;
using TheRavine.EntityControl.Virology;

public sealed class PlayerPresence
{
    private AEntity[]           _players    = Array.Empty<AEntity>();
    private Transform[]         _transforms = Array.Empty<Transform>();
    private StatsComponent[]    _stats      = Array.Empty<StatsComponent>();
    private VirologyComponent[] _virology   = Array.Empty<VirologyComponent>();
    private PlayerBody[]        _bodies     = Array.Empty<PlayerBody>();
    private float2[]            _positions  = Array.Empty<float2>();
    private int _count;

    public const int MaxBreeders = 16;

    public int Count => _count;

    public float2 PositionAt(int index) => _positions[index];

    public Transform TransformAt(int index) => _transforms[index];

    public PlayerBody BodyAt(int index) => _bodies[index];

    public void Refresh()
    {
        var players = ServiceLocator.Players.GetAllPlayers();
        int n = players.Count;
        EnsureCapacity(n);

        int k = 0;
        for (int i = 0; i < n; i++)
        {
            var p = players[i];
            if (p == null || p.IsDisposed || !p.IsActive.Value) continue;

            if (!ReferenceEquals(_players[k], p) || _transforms[k] == null)
            {
                _players[k]    = p;
                _transforms[k] = p.GetEntityComponent<TransformComponent>()?.GetEntityTransform();
                _stats[k]      = p.GetEntityComponent<StatsComponent>();
            }
            _virology[k] = p.GetEntityComponent<VirologyComponent>();
            _bodies[k]   = p.GetEntityComponent<PlayerBody>();

            var t = _transforms[k];
            if (t == null) continue;

            Vector3 w = t.position;
            _positions[k] = new float2(w.x, w.z);
            k++;
        }

        for (int i = k; i < _count; i++)
        {
            _players[i]    = null;
            _transforms[i] = null;
            _stats[i]      = null;
            _virology[i]   = null;
            _bodies[i]     = null;
        }
        _count = k;
    }

    public int MinChunkDistance(int chunkX, int chunkZ)
    {
        int best = int.MaxValue;
        for (int i = 0; i < _count; i++)
        {
            int dx = math.abs(MapGenerator.ChunkCoord(_positions[i].x) - chunkX);
            int dz = math.abs(MapGenerator.ChunkCoord(_positions[i].y) - chunkZ);
            best = math.min(best, math.max(dx, dz));
        }
        return best;
    }

    // kin: the colony whose players are passed over, as the survey passes over its agents; null takes everyone.
    public bool TryFindNearest(float2 from, float radius, ColonyState kin, out float2 position, out float distance, out Transform transform,
        out StatsComponent stats, out VirologyComponent virology)
    {
        position  = default;
        transform = null;
        stats     = null;
        virology  = null;
        distance  = -1f;
        float best = radius * radius;
        int   idx  = -1;
        for (int i = 0; i < _count; i++)
        {
            float d2 = math.distancesq(from, _positions[i]);
            if (d2 > best || (kin != null && ReferenceEquals(_bodies[i]?.Colony, kin))) continue;
            best = d2;
            idx  = i;
        }
        if (idx < 0) return false;

        position  = _positions[idx];
        transform = _transforms[idx];
        stats     = _stats[idx];
        virology  = _virology[idx];
        distance  = math.sqrt(best);
        return true;
    }

    public int FindBreeders(float2 from, float radius, IBreeder exclude, IBreeder[] result, int offset)
    {
        float r2 = radius * radius;
        int written = offset;
        for (int i = 0; i < _count && written < result.Length; i++)
        {
            var body = _bodies[i];
            if (body == null || ReferenceEquals(body, exclude) || math.distancesq(from, _positions[i]) > r2) continue;
            result[written++] = body;
        }
        return written;
    }

    public StatsComponent StatsOf(Transform player)
    {
        int i = IndexOf(player);
        return i >= 0 ? _stats[i] : null;
    }

    public VirologyComponent VirologyOf(Transform player)
    {
        int i = IndexOf(player);
        return i >= 0 ? _virology[i] : null;
    }

    public BlowResult ReportHit(Transform player, float damage, EntityModel attacker, PlayerBody striker = null)
    {
        int i = IndexOf(player);
        return i >= 0 && _players[i] is PlayerEntity hit ? hit.TakeBlow(damage, attacker, striker) : default;
    }

    private int IndexOf(Transform player)
    {
        for (int i = 0; i < _count; i++)
            if (ReferenceEquals(_transforms[i], player)) return i;
        return -1;
    }

    private void EnsureCapacity(int n)
    {
        if (n <= _players.Length) return;
        int cap = math.max(n, math.max(_players.Length << 1, 4));
        Array.Resize(ref _players, cap);
        Array.Resize(ref _transforms, cap);
        Array.Resize(ref _positions, cap);
        Array.Resize(ref _stats, cap);
        Array.Resize(ref _virology, cap);
        Array.Resize(ref _bodies, cap);
    }
}
