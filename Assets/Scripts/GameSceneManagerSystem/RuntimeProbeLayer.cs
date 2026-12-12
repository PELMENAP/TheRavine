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
// Topology (Append, Remove, one Tetrahedralize) changes only when chunks enter or leave the set. Daylight rewrites
// coefficients on a slower cadence; Unity needs a Tetrahedralize to apply them, so that is a separate, counted pass.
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
    private bool dirtyTopology;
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
        if (map == null || camera == null) return;
        Vector3 position = camera.transform.position;
        set.SetFocus(Mathf.FloorToInt(position.x / MapGenerator.chunkSize), Mathf.FloorToInt(position.z / MapGenerator.chunkSize));
        if (set.Plan(add, drop))
        {
            for (int i = 0; i < drop.Count; i++) Release(drop[i]);
            for (int i = 0; i < add.Count; i++) Acquire(add[i]);
            dirtyTopology = true;
        }
        if (dirtyTopology)
        {
            dirtyTopology = false;
            long start = Stopwatch.GetTimestamp();
            using (Tetra.Auto()) LightProbes.Tetrahedralize();
            TetraMs += Elapsed(start);
            Tetrahedralizations++;
            // Fresh groups carry the current daylight at once instead of waiting for the cadence.
            nextCoefficients = 0f;
        }
        if (Time.unscaledTime >= nextCoefficients)
        {
            nextCoefficients = Time.unscaledTime + Cadence;
            UpdateDaylight();
        }
    }

    private void Acquire(long chunk)
    {
        if (groups.ContainsKey(chunk) || !map.TryGetChunk(chunk, out ChunkData data)) return;
        long start = Stopwatch.GetTimestamp();
        using (Register.Auto())
        {
            Group group = spare.Count > 0 ? spare.Pop() : new Group();
            Place(chunk, data, group);
            group.HasLit = false;
            for (int i = 0; i < PerGroup; i++) group.Sh[i] = default;
            if (!group.Probes.SetPositionsSelf(group.Positions, false) || !group.Probes.SetSHCoefficientsSelf(group.Sh))
            {
                spare.Push(group);
                Debug.LogWarning($"Runtime probes rejected the positions of chunk {chunk}.");
                return;
            }
            LightProbes.Append(group.Probes);
            groups[chunk] = group;
            Registrations++;
        }
        RegisterMs += Elapsed(start);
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
                    int idx = MapGenerator.CellToLocalIdxTerrain((int)wx >> MapGenerator.TerrainShift, (int)wz >> MapGenerator.TerrainShift);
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

    private void UpdateDaylight()
    {
        Light sun = WorldDayPhase.Sun;
        if (sun == null || groups.Count == 0) return;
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
                ProbeDaylight next = ProbeDaylight.From(c.r, c.g, c.b, d.x, d.y, d.z, g.Tint.x, g.Tint.y, g.Tint.z, SkyFraction, GroundFraction);
                if (g.HasLit && g.Lit.SameAs(next, Quantum)) continue;
                g.Lit = next;
                g.HasLit = true;
                SphericalHarmonicsL2 sh = default;
                sh.AddAmbientLight(new Color(next.SkyR, next.SkyG, next.SkyB));
                // Direction points from the probe towards the light, so the sun's travel direction is negated.
                sh.AddDirectionalLight(new Vector3(-next.SunDirX, -next.SunDirY, -next.SunDirZ), new Color(next.SunR, next.SunG, next.SunB), 1f);
                sh.AddDirectionalLight(Vector3.down, new Color(next.GroundR, next.GroundG, next.GroundB), 1f);
                for (int i = 0; i < g.Sh.Length; i++) g.Sh[i] = sh;
                if (g.Probes.SetSHCoefficientsSelf(g.Sh)) written++;
            }
        }
        CoefficientMs += Elapsed(start);
        if (written == 0) return;
        CoefficientWrites += written;
        // Unity applies new coefficients only after a tetrahedralization, once per pass for all groups.
        start = Stopwatch.GetTimestamp();
        using (TetraCoefficients.Auto()) LightProbes.Tetrahedralize();
        CoefficientTetraMs += Elapsed(start);
        CoefficientTetrahedralizations++;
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
        dirtyTopology = false;
        if (had && SceneProbeCount() != sceneProbesAtBind)
            Debug.LogWarning($"Runtime probes: scene probe count changed from {sceneProbesAtBind} to {SceneProbeCount()} after teardown.");
    }

    public void Dispose() => Clear();
}
