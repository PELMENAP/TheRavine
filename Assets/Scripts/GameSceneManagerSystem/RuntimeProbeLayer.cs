using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using TheRavine.Base;
using TheRavine.Generator;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

// Bounded set of runtime light probes around the camera. Topology (registration, removal, tetrahedralization)
// changes only when chunks enter or leave the set; daylight coefficients are rewritten on their own slower cadence.
// Unrelated scene probes are never touched: only groups registered here are removed.
internal sealed class RuntimeProbeLayer : IDisposable
{
    private const int Radius = 2;               // chunks around the camera chunk
    private const int Side = 3;                 // probes per chunk side
    private const float LowHeight = 1.5f;       // above terrain
    private const float HighHeight = 6f;
    private const float Cadence = 0.5f;         // seconds between daylight coefficient passes
    private const float Quantum = 0.02f;        // daylight change below this skips the rewrite
    private const float SkyFraction = 0.35f, GroundFraction = 0.12f;

    private static readonly ProfilerMarker Register = new("Ravine.Probes.Register");
    private static readonly ProfilerMarker Remove = new("Ravine.Probes.Remove");
    private static readonly ProfilerMarker Tetra = new("Ravine.Probes.Tetrahedralize");
    private static readonly ProfilerMarker Coefficients = new("Ravine.Probes.Coefficients");

    private sealed class Group
    {
        public object Handle;
        public readonly Vector3[] Positions = new Vector3[Side * Side * 2];
        public readonly SphericalHarmonicsL2[] Sh = new SphericalHarmonicsL2[Side * Side * 2];
        public ProbeDaylight Lit;
        public bool HasLit;
        public Vector3 Tint = Vector3.one;
    }

    private readonly RuntimeProbeSink sink = new();
    private readonly RuntimeProbeSet set = new(Radius);
    private readonly Dictionary<long, Group> groups = new();
    private readonly Stack<Group> spare = new();
    private readonly List<long> add = new(16), drop = new(16), keys = new(64);
    private MapGenerator map;
    private float nextCoefficients;
    private bool dirtyTopology;

    public int Live => groups.Count;
    public long Registrations, Removals, Tetrahedralizations, CoefficientWrites;
    public double RegisterMs, RemoveMs, TetraMs, CoefficientMs;
    public static bool ApiAvailable => RuntimeProbeSink.Resolve();
    public string Summary =>
        $"probes {groups.Count} groups (max {set.MaxOwned}), reg {Registrations} {RegisterMs:F2} ms, rem {Removals} {RemoveMs:F2} ms, " +
        $"tetra {Tetrahedralizations} {TetraMs:F2} ms, coeff {CoefficientWrites} {CoefficientMs:F2} ms";

    public bool Bound => map != null;

    public void Bind(MapGenerator generator)
    {
        if (ReferenceEquals(map, generator)) return;
        Clear();
        map = generator;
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
            using (Tetra.Auto()) sink.Tetrahedralize();
            TetraMs += Elapsed(start);
            Tetrahedralizations++;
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
            if (!sink.TryAdd(group.Positions, group.Sh, out group.Handle))
            {
                spare.Push(group);
                return;
            }
            groups[chunk] = group;
            Registrations++;
        }
        RegisterMs += Elapsed(start);
    }

    private void Release(long chunk)
    {
        if (!groups.Remove(chunk, out Group group)) return;
        long start = Stopwatch.GetTimestamp();
        using (Remove.Auto()) sink.Remove(group.Handle);
        RemoveMs += Elapsed(start);
        Removals++;
        group.Handle = null;
        spare.Push(group);
    }

    private void Place(long chunk, ChunkData data, Group group)
    {
        int cx = (int)(chunk >> 32), cz = (int)chunk;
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
                    group.Sh[i] = default;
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
        if (sun == null || !sink.CanUpdate) return;
        Color c = sun.color.linear * sun.intensity;
        Vector3 d = sun.transform.forward;
        long start = Stopwatch.GetTimestamp();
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
                sh.AddDirectionalLight(new Vector3(-next.SunDirX, -next.SunDirY, -next.SunDirZ), new Color(next.SunR, next.SunG, next.SunB), 1f);
                sh.AddDirectionalLight(Vector3.down, new Color(next.GroundR, next.GroundG, next.GroundB), 1f);
                for (int i = 0; i < g.Sh.Length; i++) g.Sh[i] = sh;
                if (sink.Update(g.Handle, g.Sh)) CoefficientWrites++;
            }
        }
        CoefficientMs += Elapsed(start);
    }

    private static double Elapsed(long start) => (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;

    // Removes only the groups registered here, then retetrahedralizes once so the original probe layout is back.
    private void Clear()
    {
        Unbind();
        keys.Clear();
        foreach (var pair in groups) keys.Add(pair.Key);
        for (int i = 0; i < keys.Count; i++) Release(keys[i]);
        set.Release(drop);
        if (keys.Count > 0) sink.Tetrahedralize();
    }

    public void Dispose() => Clear();
}

// The only place that touches the runtime probe registration API. The calls are resolved by exact signature
// so a Unity version without them reports an unavailable API instead of failing.
internal sealed class RuntimeProbeSink
{
    private static MethodInfo addProbes, removeProbes, updateProbes, tetrahedralize;
    private static bool resolved;

    public static bool Resolve()
    {
        if (resolved) return addProbes != null && removeProbes != null && tetrahedralize != null;
        resolved = true;
        Type type = typeof(LightProbes);
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
        addProbes = type.GetMethod("AddProbes", flags, null, new[] { typeof(Vector3[]), typeof(SphericalHarmonicsL2[]) }, null);
        tetrahedralize = type.GetMethod("Tetrahedralize", flags, null, Type.EmptyTypes, null);
        if (addProbes != null)
        {
            removeProbes = type.GetMethod("RemoveProbes", flags, null, new[] { addProbes.ReturnType }, null);
            updateProbes = type.GetMethod("UpdateProbes", flags, null, new[] { addProbes.ReturnType, typeof(SphericalHarmonicsL2[]) }, null);
        }
        return addProbes != null && removeProbes != null && tetrahedralize != null;
    }

    public bool CanUpdate => Resolve() && updateProbes != null;

    public bool TryAdd(Vector3[] positions, SphericalHarmonicsL2[] sh, out object handle)
    {
        handle = null;
        if (!Resolve()) return false;
        try
        {
            handle = addProbes.Invoke(null, new object[] { positions, sh });
            return handle != null;
        }
        catch (Exception e)
        {
            Debug.LogWarning($"Runtime probe registration failed: {e.GetBaseException().Message}");
            return false;
        }
    }

    public bool Update(object handle, SphericalHarmonicsL2[] sh)
    {
        if (!CanUpdate || handle == null) return false;
        updateProbes.Invoke(null, new[] { handle, sh });
        return true;
    }

    public void Remove(object handle)
    {
        if (Resolve() && handle != null) removeProbes.Invoke(null, new[] { handle });
    }

    public void Tetrahedralize()
    {
        if (Resolve()) tetrahedralize.Invoke(null, null);
    }
}
