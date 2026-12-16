using System;
using System.Collections.Generic;
using System.Diagnostics;
using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

// Bounded set of runtime light probes around the camera, one LightProbes object per chunk (Unity 6.7 runtime API:
// constructor, SetPositionsSelf, SetSHCoefficientsSelf, Append, Remove, Tetrahedralize).
// Registrations and daylight updates share one tetrahedralization. The separate timing bucket
// counts frames where only the daylight coefficients changed.
// Unrelated scene probes are never touched: only objects created here are removed and destroyed.
internal sealed class RuntimeProbeLayer : IDisposable
{
    private const int Radius = 2;               // chunks around the camera chunk
    private const int Side = 3;                 // probes per chunk side
    private const float LowHeight = 1.5f;       // above terrain
    private const float HighHeight = 6f;
    private const float Cadence = 1f;           // seconds between daylight coefficient passes
    private const float Quantum = 0.02f;        // daylight change below this skips the rewrite
    private const float SkyFraction = 0.35f, GroundFraction = 0.12f;
    private const int PerGroup = Side * Side * 2;

    private static readonly ProfilerMarker Register = new("Ravine.Probes.Register");
    private static readonly ProfilerMarker Remove = new("Ravine.Probes.Remove");
    private static readonly ProfilerMarker Tetra = new("Ravine.Probes.Tetrahedralize");
    private static readonly ProfilerMarker Coefficients = new("Ravine.Probes.Coefficients");
    private static readonly ProfilerMarker TetraCoefficients = new("Ravine.Probes.TetrahedralizeCoefficients");

    private sealed class Group
    {
        public readonly LightProbes Probes = new(PerGroup);
        public readonly Vector3[] Positions = new Vector3[PerGroup];
        public readonly SphericalHarmonicsL2[] Sh = new SphericalHarmonicsL2[PerGroup];
        public ProbeDaylight Lit;
        public bool HasLit;
        public Vector3 Tint = Vector3.one;
    }

    private readonly Dictionary<long, Group> groups = new();
    private readonly Stack<Group> spare = new();
    private readonly RuntimeProbeSet set = new(Radius);
    private readonly List<long> add = new(16), drop = new(16), keys = new(64);
    private MapGenerator map;
    private float nextCoefficients;
    private float retryAt;
    private bool retry, failedWrite;
    public bool Ready => groups.Count != 0 && !retry && !failedWrite && WorldDayPhase.Sun != null;
    private int sceneProbesAtBind;

    public int Live => groups.Count;
    public long Registrations, Removals, Tetrahedralizations, CoefficientWrites, CoefficientTetrahedralizations;
    public double RegisterMs, RemoveMs, TetraMs, CoefficientMs, CoefficientTetraMs;
    // The API is part of the compiled Unity version; headless and null devices are screened by the capability check.
    public static bool ApiAvailable => true;
    public string Summary =>
        $"probes {groups.Count} groups (max {set.MaxOwned}), reg {Registrations} {RegisterMs:F2} ms, rem {Removals} {RemoveMs:F2} ms, " +
        $"tetra {Tetrahedralizations} {TetraMs:F2} ms, coeff {CoefficientWrites} {CoefficientMs:F2} ms, " +
        $"coeff-tetra {CoefficientTetrahedralizations} {CoefficientTetraMs:F2} ms";

    public bool Bound => map != null;

    public void Bind(MapGenerator generator)
    {
        if (ReferenceEquals(map, generator)) return;
        Clear();
        map = generator;
        sceneProbesAtBind = SceneProbeCount();
        map.ChunkLoaded += set.ChunkLoaded;
        map.ChunkUnloaded += set.ChunkUnloaded;
        map.VisitLoadedChunks(set.ChunkLoaded);
    }

    private void Unbind()
    {
        if (map == null) return;
        map.ChunkLoaded -= set.ChunkLoaded;
        map.ChunkUnloaded -= set.ChunkUnloaded;
        map = null;
    }

    public void Tick(Camera camera)
    {
        if (map == null || camera == null || WorldDayPhase.Sun == null)
            set.ClearFocus();
        else
        {
            Vector3 position = camera.transform.position;
            set.SetFocus(Mathf.FloorToInt(position.x / MapGenerator.chunkSize), Mathf.FloorToInt(position.z / MapGenerator.chunkSize));
        }
        float now = Time.unscaledTime;
        if (retry && now >= retryAt)
        {
            retry = false;
            set.Retry();
        }

        bool topology = false;
        if (set.Plan(add, drop))
        {
            for (int i = 0; i < drop.Count; i++) Release(drop[i]);
            topology = drop.Count != 0;
            for (int i = 0; i < add.Count; i++)
            {
                if (Acquire(add[i])) topology = true;
                else
                {
                    set.Reject(add[i]);
                    if (!retry) retryAt = now + Cadence;
                    retry = true;
                }
            }
        }
        bool coefficients = false;
        if (topology || now >= nextCoefficients)
        {
            nextCoefficients = now + Cadence;
            coefficients = UpdateDaylight();
        }
        if (!topology && !coefficients) return;
        // Apply both changes together so new groups never expose a separate zero-light pass.
        long start = Stopwatch.GetTimestamp();
        using ((topology ? Tetra : TetraCoefficients).Auto()) LightProbes.Tetrahedralize();
        if (topology)
        {
            TetraMs += Elapsed(start);
            Tetrahedralizations++;
        }
        else
        {
            CoefficientTetraMs += Elapsed(start);
            CoefficientTetrahedralizations++;
        }
    }

    private bool Acquire(long chunk)
    {
        if (groups.ContainsKey(chunk)) return true;
        if (!map.TryGetChunk(chunk, out ChunkData data)) return false;
        long start = Stopwatch.GetTimestamp();
        using (Register.Auto())
        {
            Group group = spare.Count > 0 ? spare.Pop() : new Group();
            Place(chunk, data, group);
            group.HasLit = false;
            Light sun = WorldDayPhase.Sun;
            if (sun == null || !group.Probes.SetPositionsSelf(group.Positions, false) ||
                !Write(group, Daylight(group, sun.color.linear * sun.intensity, sun.transform.forward)))
            {
                spare.Push(group);
                return false;
            }
            CoefficientWrites++;
            LightProbes.Append(group.Probes);
            groups[chunk] = group;
            Registrations++;
        }
        RegisterMs += Elapsed(start);
        return true;
    }

    private void Release(long chunk)
    {
        if (!groups.Remove(chunk, out Group group)) return;
        long start = Stopwatch.GetTimestamp();
        using (Remove.Auto()) LightProbes.Remove(group.Probes);
        RemoveMs += Elapsed(start);
        Removals++;
        spare.Push(group);
    }

    private void Place(long chunk, ChunkData data, Group group)
    {
        int cx = Position2Int.GetX(chunk), cz = Position2Int.GetY(chunk);
        int i = 0;
        for (int layer = 0; layer < 2; layer++)
            for (int z = 0; z < Side; z++)
                for (int x = 0; x < Side; x++, i++)
                {
                    float wx = (cx + (x + 0.5f) / Side) * MapGenerator.chunkSize;
                    float wz = (cz + (z + 0.5f) / Side) * MapGenerator.chunkSize;
                    int idx = MapGenerator.CellToLocalIdxTerrain(Mathf.FloorToInt(wx) >> MapGenerator.TerrainShift, Mathf.FloorToInt(wz) >> MapGenerator.TerrainShift);
                    float ground = data.HeightRaw.IsCreated ? data.HeightRaw[idx] : 0f;
                    group.Positions[i] = new Vector3(wx, ground + (layer == 0 ? LowHeight : HighHeight), wz);
                }
        Color tint = Color.white;
        var biomes = map.Settings != null ? map.Settings.biomesSettings : null;
        if (biomes != null && data.BiomeMap.IsCreated)
        {
            int biome = data.BiomeMap[MapGenerator.CellToLocalIdxTerrain(MapGenerator.TerrainSide / 2, MapGenerator.TerrainSide / 2)];
            if ((uint)biome < (uint)biomes.Length) tint = biomes[biome].tint.linear;
        }
        group.Tint = new Vector3(tint.r, tint.g, tint.b);
    }

    private static ProbeDaylight Daylight(Group g, Color c, Vector3 d) =>
        ProbeDaylight.From(c.r, c.g, c.b, d.x, d.y, d.z, g.Tint.x, g.Tint.y, g.Tint.z, SkyFraction, GroundFraction);

    private static bool Write(Group g, in ProbeDaylight next)
    {
        SphericalHarmonicsL2 sh = default;
        sh.AddAmbientLight(new Color(next.SkyR, next.SkyG, next.SkyB));
        var direction = new Vector3(-next.SunDirX, -next.SunDirY, -next.SunDirZ);
        sh.AddDirectionalLight(direction, new Color(next.SunR, next.SunG, next.SunB), 1f);
        sh.AddDirectionalLight(Vector3.down, new Color(next.GroundR, next.GroundG, next.GroundB), 1f);
        for (int i = 0; i < g.Sh.Length; i++) g.Sh[i] = sh;
        if (!g.Probes.SetSHCoefficientsSelf(g.Sh)) return false;
        g.Lit = next;
        g.HasLit = true;
        return true;
    }

    private bool UpdateDaylight()
    {
        Light sun = WorldDayPhase.Sun;
        failedWrite = sun == null;
        if (failedWrite || groups.Count == 0) return false;
        Color c = sun.color.linear * sun.intensity;
        Vector3 d = sun.transform.forward;
        long start = Stopwatch.GetTimestamp();
        int written = 0;
        using (Coefficients.Auto())
        {
            keys.Clear();
            foreach (var pair in groups) keys.Add(pair.Key);
            for (int k = 0; k < keys.Count; k++)
            {
                Group g = groups[keys[k]];
                var next = Daylight(g, c, d);
                if (g.HasLit && g.Lit.SameAs(next, Quantum)) continue;
                if (!Write(g, next))
                {
                    failedWrite = true;
                    continue;
                }
                written++;
            }
        }
        CoefficientMs += Elapsed(start);
        CoefficientWrites += written;
        return written > 0;
    }

    private static int SceneProbeCount() => LightmapSettings.lightProbes != null ? LightmapSettings.lightProbes.count : 0;

    private static double Elapsed(long start) => (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;

    // Removes only the groups registered here, retetrahedralizes once so the original layout is back, then destroys
    // the objects (Unity requires Remove and Tetrahedralize before Destroy to avoid a leak).
    private void Clear()
    {
        Unbind();
        bool had = groups.Count > 0;
        keys.Clear();
        foreach (var pair in groups) keys.Add(pair.Key);
        for (int i = 0; i < keys.Count; i++) Release(keys[i]);
        set.Release(drop);
        if (had) LightProbes.Tetrahedralize();
        while (spare.Count > 0)
        {
            Group group = spare.Pop();
            if (group.Probes != null) UnityEngine.Object.Destroy(group.Probes);
        }
        retry = failedWrite = false;
        retryAt = nextCoefficients = 0f;
        if (had && SceneProbeCount() != sceneProbesAtBind)
            Debug.LogWarning($"Runtime probes: scene probe count changed from {sceneProbesAtBind} to {SceneProbeCount()} after teardown.");
    }

    public void Dispose() => Clear();
}
