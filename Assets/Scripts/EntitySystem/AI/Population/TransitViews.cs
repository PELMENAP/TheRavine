using System;
using System.Collections.Generic;
using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;
using Unity.Mathematics;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Visual-only renderer for the overhead trolleybus transit network:
/// pooled suspended carriages, primitive stop platforms, configurable pole meshes, and exact catenary wire tubes.
/// Zero PhysX colliders and zero per-frame allocations after warm-up.
/// </summary>
public sealed class TransitViews : IDisposable
{
    private const int WireSampleCount = 12;
    private const int WireSides = 5;
    private const float SwayAmplitudeDeg = 1.6f;
    private const float SwayFreq = 1.4f;

    private readonly GameObject _carriagePrefab;
    private readonly GameObject _polePrefab;
    private readonly Material _wireMaterialOverride;
    private readonly Material _poleMaterialOverride;
    private readonly Transform _parent;
    private readonly byte[] _read = new byte[TransitSnapshotCodec.MaxMessageSize];
    private readonly byte[] _readNetwork = new byte[TransitSnapshotCodec.MaxNetworkSize];
    private int _networkRevision = -1;

    private Material _fallbackWireMaterial;
    private Material _fallbackPoleMaterial;
    private Material _fallbackStopMaterial;
    private readonly Dictionary<int, Mesh> _poleMeshesByHeight = new();
    private MapGenerator _map;
    private bool[] _poleHeightSynced = Array.Empty<bool>();
    private readonly Dictionary<long, List<int>> _polesByChunk = new();
    private readonly List<long> _pendingChunks = new();
    private readonly HashSet<long> _pendingChunkSet = new();
    private int _builtWireCount = 1;
    private float _builtWireSep = 0.5f;
    private float _builtWireRadius = 0.06f;

    private TransitNetwork _network;
    private GameObject[] _stopObjects = Array.Empty<GameObject>();
    private TextMesh[] _stopLabels = Array.Empty<TextMesh>();
    private int[] _stopLabelIds = Array.Empty<int>();
    private GameObject[] _poleObjects = Array.Empty<GameObject>();
    private GameObject[] _wireObjects = Array.Empty<GameObject>();
    private Mesh[] _wireMeshes = Array.Empty<Mesh>();
    private bool _infrastructureBuilt;

    private readonly int[] _ids = new int[TransitSnapshotCodec.MaxEntries];
    private readonly GameObject[] _carriages = new GameObject[TransitSnapshotCodec.MaxEntries];
    private readonly int[] _spanIndices = new int[TransitSnapshotCodec.MaxEntries];
    private readonly float[] _targetU = new float[TransitSnapshotCodec.MaxEntries];
    private readonly float[] _currentU = new float[TransitSnapshotCodec.MaxEntries];
    private readonly bool[] _dwelling = new bool[TransitSnapshotCodec.MaxEntries];
    private readonly int[] _passengerCounts = new int[TransitSnapshotCodec.MaxEntries];
    private readonly int[] _cargoCounts = new int[TransitSnapshotCodec.MaxEntries];
    private readonly double[] _expire = new double[TransitSnapshotCodec.MaxEntries];

    private readonly Vector3[] _wirePoints = new Vector3[WireSampleCount];
    private readonly OverheadLineMeshBuilder.Surface _wireSurface = new();
    private readonly Plane[] _frustumPlanes = new Plane[6];
    private bool _registered;
    private bool _disposed;

    public int Count { get; private set; }
    public int Rejected { get; private set; }

    public TransitViews(GameObject carriagePrefab, GameObject polePrefab, Material wireMaterial, Material poleMaterial, Transform parent)
    {
        _carriagePrefab = carriagePrefab;
        _polePrefab = polePrefab;
        _wireMaterialOverride = wireMaterial;
        _poleMaterialOverride = poleMaterial;
        _parent = parent;
    }

    public void SetNetwork(TransitNetwork network)
    {
        if (ReferenceEquals(_network, network)) return;
        ClearInfrastructure();
        _network = network;
        if (_network != null && _network.StopCount > 0) BuildInfrastructure();
    }

    public void Listen()
    {
        NetworkManager network = NetworkManager.Singleton;
        if (_registered || network == null || network.CustomMessagingManager == null) return;
        network.CustomMessagingManager.RegisterNamedMessageHandler(TransitSnapshotCodec.MessageName, OnMessage);
        network.CustomMessagingManager.RegisterNamedMessageHandler(TransitSnapshotCodec.NetworkMessageName, OnNetworkMessage);
        _registered = true;
    }

    private void OnNetworkMessage(ulong senderClientId, FastBufferReader reader)
    {
        if (_disposed || senderClientId != NetworkManager.ServerClientId) return;
        int length = reader.Length;
        if (length < TransitSnapshotCodec.NetworkHeaderSize || length > TransitSnapshotCodec.MaxNetworkSize)
        {
            Rejected++;
            return;
        }
        byte[] read = _readNetwork;
        reader.ReadBytesSafe(ref read, length);
        if (!TransitSnapshotCodec.TryReadNetwork(read, length, out int revision, out TransitSave save))
        {
            Rejected++;
            return;
        }
        if (revision == _networkRevision) return;
        _networkRevision = revision;

        ServiceLocator.Services.TryGet(out TheRavine.Generator.MapGenerator map);
        SimulationRules rules = SimulationRules.Active;
        TransitNetwork rebuilt = TransitNetwork.FromContract(
            save,
            rules.TransitPoleSpacing,
            rules.TransitPoleHeight,
            rules.TransitPoleBaseClearance,
            rules.TransitWireSag,
            xz => TransitNetwork.SampleWorldGroundY(map, xz),
            xz => TransitNetwork.SampleWorldWaterY(map, xz),
            rules.TransitLineHeightMultiplier,
            rules.TransitPoleEmbedDepth);
        SetNetwork(rebuilt);
    }

    private void OnMessage(ulong senderClientId, FastBufferReader reader)
    {
        if (_disposed || senderClientId != NetworkManager.ServerClientId) return;
        int length = reader.Length;
        if (length < TransitSnapshotCodec.HeaderSize || length > TransitSnapshotCodec.MaxMessageSize)
        {
            Rejected++;
            return;
        }
        byte[] read = _read;
        reader.ReadBytesSafe(ref read, length);
        Apply(read, length, SimulationClock.TimeD);
    }

    public void Apply(byte[] data, int length, double now)
    {
        if (_disposed || !TransitSnapshotCodec.TryReadHeader(data, length, out int count, out int ttlMs))
        {
            Rejected++;
            return;
        }

        for (int i = 0; i < count; i++)
        {
            if (!TransitSnapshotCodec.TryReadEntry(data, i, out var entry))
            {
                Rejected++;
                continue;
            }

            int slot = Array.IndexOf(_ids, entry.Id, 0, Count);
            if (slot < 0)
            {
                if (Count == _ids.Length) continue;
                slot = Count++;
                ShowCarriage(slot, entry.Id, entry.SpanIndex, entry.U);
            }
            else if (_spanIndices[slot] != entry.SpanIndex)
            {
                _currentU[slot] = entry.U;
            }
            _spanIndices[slot] = entry.SpanIndex;
            _targetU[slot] = entry.U;
            _dwelling[slot] = entry.Dwell;
            _passengerCounts[slot] = entry.PassengerCount;
            _cargoCounts[slot] = entry.CargoCount;
            _expire[slot] = now + ttlMs * 0.001;
        }
    }

    public void Tick(double now, float dt, float smoothing)
    {
        if (_disposed || _network == null) return;
        EnsureMapBound();
        if (!_infrastructureBuilt && _network.StopCount > 0) BuildInfrastructure();
        else if (_infrastructureBuilt && _pendingChunks.Count > 0) DrainPendingChunks();

        SimulationRules rules = SimulationRules.Active;
        float drawDist = rules.TransitWireDrawDistance;
        float drawDistSq = drawDist * drawDist;

        Camera cam = Camera.main;
        bool hasCam = cam != null;
        Vector3 camPos = hasCam ? cam.transform.position : Vector3.zero;
        if (hasCam) GeometryUtility.CalculateFrustumPlanes(cam, _frustumPlanes);

        // Distance- and frustum-cull poles and wires independent of whether intermediate ChunkData is loaded.
        if (_infrastructureBuilt)
            CullInfrastructure(hasCam, camPos, drawDist, drawDistSq);

        if (Count == 0) return;

        float k = 1f - math.exp(-math.max(smoothing, 0f) * math.max(dt, 0f));
        for (int i = Count - 1; i >= 0; i--)
        {
            if (now > _expire[i])
            {
                HideCarriage(i);
                continue;
            }

            float u = math.lerp(_currentU[i], _targetU[i], k);
            _currentU[i] = u;
            int spanIndex = _spanIndices[i];
            Vector3 wirePos = _network.EvaluateSpan(spanIndex, u);
            // Both TransitCarriage.prefab and the primitive fallback anchor the top of HangerRod at local y = 0,
            // so the transform sits directly on the wire midpoint with no extra hangOffset subtraction.
            Transform tr = _carriages[i].transform;
            tr.position = wirePos;
            Vector3 fwd = _network.SpanDirectionXZ(spanIndex);
            Quaternion yaw = Quaternion.LookRotation(fwd, Vector3.up);
            float sway = _dwelling[i] ? 0f : math.sin((float)now * SwayFreq + _ids[i]) * SwayAmplitudeDeg;
            tr.rotation = yaw * Quaternion.Euler(0f, 0f, sway);
        }
    }

    private void CullInfrastructure(bool hasCam, Vector3 camPos, float drawDist, float drawDistSq)
    {
        for (int i = 0; i < _poleObjects.Length; i++)
        {
            GameObject go = _poleObjects[i];
            if (go == null) continue;
            ref readonly TransitNetwork.Pole pole = ref _network.GetPole(i);
            bool visible = !hasCam || (pole.BasePosition - camPos).sqrMagnitude <= drawDistSq;
            if (visible && hasCam)
            {
                var bounds = new Bounds(new Vector3(pole.BasePosition.x, pole.BasePosition.y + pole.Height * 0.5f, pole.BasePosition.z),
                    new Vector3(5f, pole.Height + 2f, 5f));
                visible = GeometryUtility.TestPlanesAABB(_frustumPlanes, bounds);
            }
            if (visible && _map != null && (uint)i < (uint)_poleHeightSynced.Length && !_poleHeightSynced[i])
                SyncPoleHeight(i, rebuildWires: true);
            if (go.activeSelf != visible) go.SetActive(visible);
        }
        for (int i = 0; i < _wireObjects.Length; i++)
        {
            GameObject go = _wireObjects[i];
            if (go == null) continue;
            ref readonly TransitNetwork.Span span = ref _network.GetSpan(i);
            Vector3 mid = (span.Start + span.End) * 0.5f;
            float maxR = drawDist + span.Length * 0.5f;
            bool visible = !hasCam || (mid - camPos).sqrMagnitude <= maxR * maxR;
            if (visible && hasCam)
            {
                var bounds = new Bounds(mid, new Vector3(
                    Mathf.Abs(span.End.x - span.Start.x) + 2f,
                    Mathf.Abs(span.End.y - span.Start.y) + span.Sag + 2f,
                    Mathf.Abs(span.End.z - span.Start.z) + 2f));
                visible = GeometryUtility.TestPlanesAABB(_frustumPlanes, bounds);
            }
            if (go.activeSelf != visible) go.SetActive(visible);
        }
    }

    private void BuildInfrastructure()
    {
        _infrastructureBuilt = true;
        EnsureMapBound();
        SimulationRules rules = SimulationRules.Active;
        Material wireMat = _wireMaterialOverride != null ? _wireMaterialOverride : EnsureFallbackWireMaterial();
        Material poleMat = ResolvePoleMaterial();
        Material stopMat = EnsureFallbackStopMaterial();

        // Bucket all poles by chunk key and snap any pole whose chunk is already loaded before placing geometry.
        int poleCount = _network.PoleCount;
        _poleHeightSynced = new bool[poleCount];
        _polesByChunk.Clear();
        _pendingChunks.Clear();
        _pendingChunkSet.Clear();
        for (int i = 0; i < poleCount; i++)
        {
            ref readonly TransitNetwork.Pole pole = ref _network.GetPole(i);
            long cell = Position2Int.Pack((int)math.floor(pole.BasePosition.x), (int)math.floor(pole.BasePosition.z));
            long chunkKey = MapGenerator.WorldToChunk(cell);
            if (!_polesByChunk.TryGetValue(chunkKey, out List<int> list))
            {
                list = new List<int>(4);
                _polesByChunk[chunkKey] = list;
            }
            list.Add(i);
            if (_map != null && _map.TrySampleHeightBilinear(pole.BasePosition.x, pole.BasePosition.z, out float loaded))
            {
                _network.UpdatePoleGroundY(i, loaded, _map.WaterSurfaceY(pole.BasePosition.z));
                _poleHeightSynced[i] = true;
            }
        }

        // Stops: primitive platform cube + post/sign + TextMesh label.
        int stopCount = _network.StopCount;
        _stopObjects = new GameObject[stopCount];
        _stopLabels = new TextMesh[stopCount];
        _stopLabelIds = new int[stopCount];
        for (int i = 0; i < stopCount; i++)
        {
            ref readonly TransitNetwork.Stop stop = ref _network.GetStop(i);
            var root = new GameObject($"TransitStop_{stop.ColonyId}");
            root.transform.SetParent(_parent, false);
            root.transform.position = stop.Position;

            var platform = GameObject.CreatePrimitive(PrimitiveType.Cube);
            platform.name = "Platform";
            UnityEngine.Object.Destroy(platform.GetComponent<Collider>());
            platform.transform.SetParent(root.transform, false);
            platform.transform.localPosition = new Vector3(0f, 0.25f, 0f);
            platform.transform.localScale = new Vector3(6f, 0.5f, 3f);
            if (stopMat != null) platform.GetComponent<MeshRenderer>().sharedMaterial = stopMat;

            var post = GameObject.CreatePrimitive(PrimitiveType.Cube);
            post.name = "SignPost";
            UnityEngine.Object.Destroy(post.GetComponent<Collider>());
            post.transform.SetParent(root.transform, false);
            post.transform.localPosition = new Vector3(2.4f, 1.8f, 0f);
            post.transform.localScale = new Vector3(0.2f, 3.2f, 0.2f);
            if (poleMat != null) post.GetComponent<MeshRenderer>().sharedMaterial = poleMat;

            var labelGo = new GameObject("StopLabel");
            labelGo.transform.SetParent(root.transform, false);
            labelGo.transform.localPosition = new Vector3(2.4f, 3.7f, 0f);
            var label = labelGo.AddComponent<TextMesh>();
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (label.font != null) labelGo.GetComponent<MeshRenderer>().sharedMaterial = label.font.material;
            label.anchor = TextAnchor.LowerCenter;
            label.characterSize = 0.14f;
            label.fontSize = 42;
            label.text = $"Line stop #{stop.ColonyId}";

            _stopObjects[i] = root;
            _stopLabels[i] = label;
            _stopLabelIds[i] = stop.ColonyId;
        }

        // Poles: use stop prefab only when height matches stop pole height so tall line poles never stretch cross-arms.
        _poleObjects = new GameObject[poleCount];
        for (int i = 0; i < poleCount; i++)
        {
            ref readonly TransitNetwork.Pole pole = ref _network.GetPole(i);
            GameObject go;
            bool matchesPrefabHeight = _polePrefab != null && Mathf.Abs(pole.Height - rules.TransitPoleHeight) <= 0.25f;
            if (matchesPrefabHeight)
            {
                go = UnityEngine.Object.Instantiate(_polePrefab, _parent);
            }
            else
            {
                go = new GameObject($"TransitPole_{i}");
                go.transform.SetParent(_parent, false);
                var child = new GameObject("PoleMesh");
                child.transform.SetParent(go.transform, false);
                child.transform.localPosition = new Vector3(-OverheadLineMeshBuilder.DefaultInsulatorCenterX, 0f, 0f);
                child.AddComponent<MeshFilter>().sharedMesh = GetOrBuildPoleMesh(pole.Height, rules.TransitPoleHeight, rules.TransitWireSeparation);
                child.AddComponent<MeshRenderer>().sharedMaterial = poleMat;
            }
            go.transform.position = pole.BasePosition;
            Vector3 tangent = ComputePoleTangent(i);
            // Cross-arm lies along local +X, perpendicular to wire forward (+Z).
            go.transform.rotation = Quaternion.LookRotation(tangent, Vector3.up);
            _poleObjects[i] = go;
        }

        // Hanging wires: exact MenuCatenaryMath curves for each parallel wire, zero colliders.
        int spanCount = _network.SpanCount;
        _builtWireCount = math.max(rules.TransitWireCount, 1);
        _builtWireSep = rules.TransitWireSeparation;
        _builtWireRadius = math.max(rules.TransitWireThickness * 0.5f, 0.01f);
        _wireObjects = new GameObject[spanCount];
        _wireMeshes = new Mesh[spanCount * _builtWireCount];

        for (int s = 0; s < spanCount; s++)
        {
            ref readonly TransitNetwork.Span span = ref _network.GetSpan(s);
            if (span.IsReverseDuplicate) continue;

            var spanGo = new GameObject($"TransitSpan_{s}");
            spanGo.transform.SetParent(_parent, false);

            for (int w = 0; w < _builtWireCount; w++)
            {
                var mesh = new Mesh { name = $"TransitWire_{s}_{w}" };
                var wireGo = new GameObject($"Wire_{w}");
                wireGo.transform.SetParent(spanGo.transform, false);
                wireGo.AddComponent<MeshFilter>().sharedMesh = mesh;
                wireGo.AddComponent<MeshRenderer>().sharedMaterial = wireMat;
                _wireMeshes[s * _builtWireCount + w] = mesh;
            }
            RebuildSpanWireMeshes(s);
            _wireObjects[s] = spanGo;
        }

        // Mark already terrain-synced infrastructure as static shadow casters (stops skip TextMesh labels).
        for (int i = 0; i < poleCount; i++)
        {
            if (!_poleHeightSynced[i]) continue;
            MarkStaticShadowCaster(_poleObjects[i], true);
            ref readonly TransitNetwork.Pole pole = ref _network.GetPole(i);
            if (pole.IsStopPole && (uint)pole.StopIndex < (uint)_stopObjects.Length)
                MarkStaticShadowCaster(_stopObjects[pole.StopIndex], true);
        }
        for (int s = 0; s < spanCount; s++)
        {
            ref readonly TransitNetwork.Span span = ref _network.GetSpan(s);
            if (!span.IsReverseDuplicate && _poleHeightSynced[span.StartPole] && _poleHeightSynced[span.EndPole])
                MarkStaticShadowCaster(_wireObjects[s], true);
        }
    }

    private void RebuildSpanWireMeshes(int spanIndex)
    {
        if ((uint)spanIndex >= (uint)_network.SpanCount) return;
        ref readonly TransitNetwork.Span span = ref _network.GetSpan(spanIndex);
        if (span.IsReverseDuplicate) return;

        Vector3 fwd = _network.SpanDirectionXZ(spanIndex);
        Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
        int baseIdx = spanIndex * _builtWireCount;
        for (int w = 0; w < _builtWireCount; w++)
        {
            Mesh mesh = _wireMeshes[baseIdx + w];
            if (mesh == null) continue;
            float offset = (_builtWireCount == 1) ? 0f : (w - (_builtWireCount - 1) * 0.5f) * _builtWireSep;
            Vector3 shift = right * offset;
            MenuCatenaryMath.SampleLine(span.Start + shift, span.End + shift, span.Sag, _wirePoints);
            OverheadLineMeshBuilder.BuildOverheadWireMesh(_wirePoints, _builtWireRadius, WireSides, _wireSurface).FillMesh(mesh, false);
        }
    }

    private void EnsureMapBound()
    {
        if (_map != null) return;
        if (!ServiceLocator.Services.TryGet(out MapGenerator map) || map == null) return;
        _map = map;
        _map.ChunkLoaded += OnChunkLoaded;
    }

    private void UnbindMap()
    {
        if (_map == null) return;
        _map.ChunkLoaded -= OnChunkLoaded;
        _map = null;
    }

    private void OnChunkLoaded(long chunkKey)
    {
        if (_disposed || !_infrastructureBuilt || !_polesByChunk.ContainsKey(chunkKey)) return;
        if (_pendingChunkSet.Add(chunkKey))
            _pendingChunks.Add(chunkKey);
    }

    private void DrainPendingChunks()
    {
        for (int i = 0; i < _pendingChunks.Count; i++)
        {
            long key = _pendingChunks[i];
            if (!_polesByChunk.TryGetValue(key, out List<int> poles)) continue;
            for (int p = 0; p < poles.Count; p++)
                SyncPoleHeight(poles[p], rebuildWires: true);
        }
        _pendingChunks.Clear();
        _pendingChunkSet.Clear();
    }

    private void SyncPoleHeight(int poleIndex, bool rebuildWires)
    {
        if (_map == null || (uint)poleIndex >= (uint)_network.PoleCount) return;
        ref readonly TransitNetwork.Pole pole = ref _network.GetPole(poleIndex);
        if (!_map.TrySampleHeightBilinear(pole.BasePosition.x, pole.BasePosition.z, out float loaded)) return;
        bool wasSynced = _poleHeightSynced[poleIndex];
        _poleHeightSynced[poleIndex] = true;

        bool moved = _network.UpdatePoleGroundY(poleIndex, loaded, _map.WaterSurfaceY(pole.BasePosition.z));
        if (!moved && wasSynced) return;

        ref readonly TransitNetwork.Pole updated = ref _network.GetPole(poleIndex);
        GameObject poleGo = (uint)poleIndex < (uint)_poleObjects.Length ? _poleObjects[poleIndex] : null;
        GameObject stopGo = updated.IsStopPole && (uint)updated.StopIndex < (uint)_stopObjects.Length ? _stopObjects[updated.StopIndex] : null;
        if (moved)
        {
            MarkStaticShadowCaster(poleGo, false);
            MarkStaticShadowCaster(stopGo, false);
            if (poleGo != null)
            {
                poleGo.transform.position = updated.BasePosition;
                MeshFilter mf = poleGo.GetComponentInChildren<MeshFilter>();
                if (mf != null)
                {
                    SimulationRules rules = SimulationRules.Active;
                    mf.sharedMesh = GetOrBuildPoleMesh(updated.Height, rules.TransitPoleHeight, rules.TransitWireSeparation);
                }
            }
            if (stopGo != null)
                stopGo.transform.position = _network.GetStop(updated.StopIndex).Position;
        }
        MarkStaticShadowCaster(poleGo, true);
        MarkStaticShadowCaster(stopGo, true);

        if (!rebuildWires) return;
        for (int s = 0; s < _network.SpanCount; s++)
        {
            ref readonly TransitNetwork.Span span = ref _network.GetSpan(s);
            if (span.IsReverseDuplicate || (span.StartPole != poleIndex && span.EndPole != poleIndex)) continue;
            GameObject wireGo = (uint)s < (uint)_wireObjects.Length ? _wireObjects[s] : null;
            if (moved)
            {
                MarkStaticShadowCaster(wireGo, false);
                RebuildSpanWireMeshes(s);
            }
            if (_poleHeightSynced[span.StartPole] && _poleHeightSynced[span.EndPole])
                MarkStaticShadowCaster(wireGo, true);
        }
    }

    private static void MarkStaticShadowCaster(GameObject go, bool isStatic)
    {
        if (go == null) return;
        MeshRenderer[] renderers = go.GetComponentsInChildren<MeshRenderer>(true);
        for (int i = 0; i < renderers.Length; i++)
            if (renderers[i].GetComponent<TextMesh>() == null)
                renderers[i].staticShadowCaster = isStatic;
    }

    private Vector3 ComputePoleTangent(int poleIndex)
    {
        Vector3 incoming = Vector3.zero;
        Vector3 outgoing = Vector3.zero;
        for (int i = 0; i < _network.SpanCount; i++)
        {
            ref readonly TransitNetwork.Span span = ref _network.GetSpan(i);
            if (span.IsReverseDuplicate) continue;
            if (span.EndPole == poleIndex) incoming += _network.SpanDirectionXZ(i);
            if (span.StartPole == poleIndex) outgoing += _network.SpanDirectionXZ(i);
        }
        Vector3 sum = incoming + outgoing;
        sum.y = 0f;
        if (sum.sqrMagnitude > 1e-6f) return sum.normalized;
        if (outgoing.sqrMagnitude > 1e-6f) return outgoing.normalized;
        if (incoming.sqrMagnitude > 1e-6f) return incoming.normalized;
        return Vector3.forward;
    }

    private void ShowCarriage(int slot, int id, int spanIndex, float u)
    {
        if (_carriages[slot] == null) CreateCarriage(slot);
        _ids[slot] = id;
        _spanIndices[slot] = spanIndex;
        _currentU[slot] = u;
        _targetU[slot] = u;
        _carriages[slot].SetActive(true);
    }

    private void CreateCarriage(int slot)
    {
        GameObject go;
        if (_carriagePrefab != null)
        {
            go = UnityEngine.Object.Instantiate(_carriagePrefab, _parent);
        }
        else
        {
            go = new GameObject($"TransitCarriage_{slot}");
            go.transform.SetParent(_parent, false);
            float hang = SimulationRules.Active.TransitCarriageHangOffset;

            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = "Body";
            UnityEngine.Object.Destroy(body.GetComponent<Collider>());
            body.transform.SetParent(go.transform, false);
            body.transform.localPosition = new Vector3(0f, -hang - 1.1f, 0f);
            body.transform.localScale = new Vector3(2.2f, 2.2f, 6.5f);

            var rod = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            rod.name = "HangerRod";
            UnityEngine.Object.Destroy(rod.GetComponent<Collider>());
            rod.transform.SetParent(go.transform, false);
            rod.transform.localPosition = new Vector3(0f, -hang * 0.5f, 0f);
            rod.transform.localScale = new Vector3(0.09f, hang * 0.5f, 0.09f);
        }
        _carriages[slot] = go;
    }

    private void HideCarriage(int slot)
    {
        _carriages[slot].SetActive(false);
        int last = --Count;
        if (slot == last) return;

        (_carriages[slot], _carriages[last]) = (_carriages[last], _carriages[slot]);
        _ids[slot] = _ids[last];
        _spanIndices[slot] = _spanIndices[last];
        _currentU[slot] = _currentU[last];
        _targetU[slot] = _targetU[last];
        _dwelling[slot] = _dwelling[last];
        _passengerCounts[slot] = _passengerCounts[last];
        _cargoCounts[slot] = _cargoCounts[last];
        _expire[slot] = _expire[last];
    }

    private Material EnsureFallbackWireMaterial()
        => _fallbackWireMaterial ??= MakeMetalMaterial("TransitWireFallback", new Color(0.08f, 0.08f, 0.09f, 1f), 0.7f, 0.45f);

    private Material EnsureFallbackPoleMaterial()
        => _fallbackPoleMaterial ??= MakeMetalMaterial("TransitPoleFallback", new Color(0.24f, 0.25f, 0.27f, 1f), 0.35f, 0.35f);

    private Material EnsureFallbackStopMaterial()
        => _fallbackStopMaterial ??= MakeMetalMaterial("TransitStopFallback", new Color(0.32f, 0.31f, 0.29f, 1f), 0.1f, 0.2f);

    private Material ResolvePoleMaterial()
    {
        if (_poleMaterialOverride != null) return _poleMaterialOverride;
        if (_polePrefab != null)
        {
            var r = _polePrefab.GetComponentInChildren<MeshRenderer>();
            if (r != null && r.sharedMaterial != null) return r.sharedMaterial;
        }
        return EnsureFallbackPoleMaterial();
    }

    private Mesh GetOrBuildPoleMesh(float height, float stopHeight, float separation)
    {
        int key = Mathf.RoundToInt(height * 10f);
        if (_poleMeshesByHeight.TryGetValue(key, out Mesh cached) && cached != null)
            return cached;
        float scale = Mathf.Clamp(Mathf.Sqrt(height / Mathf.Max(stopHeight, 1f)), 1f, 4f);
        Mesh mesh = OverheadLineMeshBuilder.BuildSupportPole(
            height,
            true,
            separation,
            OverheadLineMeshBuilder.DefaultBaseSize * scale,
            OverheadLineMeshBuilder.DefaultTopSize * scale).ToMesh($"TransitPole_{key}");
        _poleMeshesByHeight[key] = mesh;
        return mesh;
    }

    private static Material MakeMetalMaterial(string name, Color color, float metallic, float smoothness)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        if (shader == null) return null;
        var mat = new Material(shader) { name = name, enableInstancing = true };
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        else if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
        return mat;
    }

    private void ClearInfrastructure()
    {
        for (int i = 0; i < _stopObjects.Length; i++)
            if (_stopObjects[i] != null) UnityEngine.Object.Destroy(_stopObjects[i]);
        for (int i = 0; i < _poleObjects.Length; i++)
            if (_poleObjects[i] != null) UnityEngine.Object.Destroy(_poleObjects[i]);
        for (int i = 0; i < _wireObjects.Length; i++)
            if (_wireObjects[i] != null) UnityEngine.Object.Destroy(_wireObjects[i]);
        for (int i = 0; i < _wireMeshes.Length; i++)
            if (_wireMeshes[i] != null) UnityEngine.Object.Destroy(_wireMeshes[i]);
        _stopObjects = Array.Empty<GameObject>();
        _stopLabels = Array.Empty<TextMesh>();
        _stopLabelIds = Array.Empty<int>();
        _poleObjects = Array.Empty<GameObject>();
        _wireObjects = Array.Empty<GameObject>();
        _wireMeshes = Array.Empty<Mesh>();
        _poleHeightSynced = Array.Empty<bool>();
        _polesByChunk.Clear();
        _pendingChunks.Clear();
        _pendingChunkSet.Clear();
        _infrastructureBuilt = false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        UnbindMap();

        NetworkManager network = NetworkManager.Singleton;
        if (_registered && network != null && network.CustomMessagingManager != null)
        {
            network.CustomMessagingManager.UnregisterNamedMessageHandler(TransitSnapshotCodec.MessageName);
            network.CustomMessagingManager.UnregisterNamedMessageHandler(TransitSnapshotCodec.NetworkMessageName);
        }
        _registered = false;

        ClearInfrastructure();
        for (int i = 0; i < _carriages.Length; i++)
            if (_carriages[i] != null) UnityEngine.Object.Destroy(_carriages[i]);
        if (_fallbackWireMaterial != null) UnityEngine.Object.Destroy(_fallbackWireMaterial);
        if (_fallbackPoleMaterial != null) UnityEngine.Object.Destroy(_fallbackPoleMaterial);
        if (_fallbackStopMaterial != null) UnityEngine.Object.Destroy(_fallbackStopMaterial);
        foreach (Mesh m in _poleMeshesByHeight.Values)
            if (m != null) UnityEngine.Object.Destroy(m);
        _poleMeshesByHeight.Clear();
        Count = 0;
    }
}
