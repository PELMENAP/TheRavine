using System;
using Unity.Mathematics;
using Unity.Netcode;
using UnityEngine;

using TheRavine.Generator;

// Pooled pictures of caravans: the cargo and how many guard it. The simulation never reads them.
public sealed class CaravanViews : IDisposable
{
    private const float Lift = 0.6f;

    private readonly GameObject _prefab;
    private readonly Transform _parent;
    private readonly byte[] _read = new byte[CaravanSnapshotCodec.MaxMessageSize];

    private readonly byte[] _patterns = new byte[CaravanSnapshotCodec.MaxEntries];
    private readonly int[] _ids = new int[CaravanSnapshotCodec.MaxEntries];
    private readonly GameObject[] _objects = new GameObject[CaravanSnapshotCodec.MaxEntries];
    private readonly TextMesh[] _labels = new TextMesh[CaravanSnapshotCodec.MaxEntries];
    private readonly float2[] _targets = new float2[CaravanSnapshotCodec.MaxEntries];
    private readonly double[] _expire = new double[CaravanSnapshotCodec.MaxEntries];
    // What the label shows now, so that text is built only when it changes.
    private readonly int[] _shown = new int[CaravanSnapshotCodec.MaxEntries];

    private MapGenerator _map;
    private bool _registered;
    private bool _disposed;

    public int Count { get; private set; }
    public int Rejected { get; private set; }

    // Until art is assigned a plain block stands in.
    public CaravanViews(GameObject prefab, Transform parent)
    {
        _prefab = prefab;
        _parent = parent;
    }

    // A client hears the server; the server's own screen is fed by the stream.
    public void Listen()
    {
        NetworkManager network = NetworkManager.Singleton;
        if (_registered || network == null || network.CustomMessagingManager == null) return;

        network.CustomMessagingManager.RegisterNamedMessageHandler(CaravanSnapshotCodec.MessageName, OnMessage);
        _registered = true;
    }

    private void OnMessage(ulong senderClientId, FastBufferReader reader)
    {
        if (_disposed || senderClientId != NetworkManager.ServerClientId) return;

        int length = reader.Length;
        if (length < CaravanSnapshotCodec.HeaderSize || length > CaravanSnapshotCodec.MaxMessageSize)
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
        if (_disposed || !CaravanSnapshotCodec.TryReadHeader(data, length, out int count, out int ttlMs))
        {
            Rejected++;
            return;
        }

        for (int i = 0; i < count; i++)
        {
            if (!CaravanSnapshotCodec.TryReadEntry(data, i, out var entry))
            {
                Rejected++;
                continue;
            }

            int slot = Array.IndexOf(_ids, entry.Id, 0, Count);
            if (slot < 0)
            {
                if (Count == _ids.Length) continue;
                slot = Count++;
                Show(slot, entry.Id, entry.Position);
            }
            _patterns[slot] = entry.Pattern;
            _targets[slot] = entry.Position;
            _expire[slot] = now + ttlMs * 0.001;

            int cargo = (int)math.min(math.ceil(entry.Cargo), 100000f);
            int shown = cargo * 1024 + entry.Guards * 4 + (int)entry.Kind + 1;
            if (_shown[slot] == shown) continue;
            _shown[slot] = shown;
            _labels[slot].text = entry.Kind == CargoKind.Goods
                ? $"торговец · товар {cargo}"
                : $"{(entry.Kind == CargoKind.Stone ? "камень" : "еда")} {cargo} · охрана {entry.Guards}";
        }
    }

    public void Tick(double now, float dt, float smoothing)
    {
        if (_disposed || Count == 0) return;
        if (_map == null) ServiceLocator.Services.TryGet(out _map);

        float k = 1f - math.exp(-math.max(smoothing, 0f) * math.max(dt, 0f));
        Camera camera = Camera.main;
        for (int i = Count - 1; i >= 0; i--)
        {
            if (now > _expire[i])
            {
                Hide(i);
                continue;
            }

            Transform body = _objects[i].transform;
            Vector3 at = body.position;
            float2 next = math.lerp(new float2(at.x, at.z), _targets[i], k);
            float height = _map != null && _map.TrySampleHeightBilinear(next.x, next.y, out float ground) ? ground + Lift : at.y;
            body.position = new Vector3(next.x, height, next.y);
            if (camera != null) _labels[i].transform.rotation = camera.transform.rotation;
        }
    }

    internal void DrawPatterns(TheRavine.EntitySystem.Entities.ColonyPatternRenderer batch)
    {
        for (int i = 0; i < Count; i++)
            if (_patterns[i] != 0) batch.Flag(_objects[i].transform.position, _patterns[i]);
    }

    private void Show(int slot, int id, float2 position)
    {
        // Slots beyond the live count keep their objects: that is the pool.
        if (_objects[slot] == null) Create(slot);
        _ids[slot] = id;
        _shown[slot] = 0;
        float height = _map != null && _map.TrySampleHeightBilinear(position.x, position.y, out float ground) ? ground + Lift : Lift;
        _objects[slot].transform.position = new Vector3(position.x, height, position.y);
        _objects[slot].SetActive(true);
    }

    private void Create(int slot)
    {
        GameObject go;
        if (_prefab != null) go = UnityEngine.Object.Instantiate(_prefab, _parent);
        else
        {
            go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.transform.SetParent(_parent, false);
            UnityEngine.Object.Destroy(go.GetComponent<Collider>());
        }

        var label = go.GetComponentInChildren<TextMesh>();
        if (label == null)
        {
            var holder = new GameObject("CaravanLabel");
            holder.transform.SetParent(go.transform, false);
            holder.transform.localPosition = Vector3.up * 1.2f;
            label = holder.AddComponent<TextMesh>();
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            holder.GetComponent<MeshRenderer>().sharedMaterial = label.font.material;
            label.anchor = TextAnchor.LowerCenter;
            label.characterSize = 0.1f;
            label.fontSize = 48;
        }
        _objects[slot] = go;
        _labels[slot] = label;
    }

    private void Hide(int slot)
    {
        _objects[slot].SetActive(false);
        int last = --Count;
        if (slot == last) return;

        (_objects[slot], _objects[last]) = (_objects[last], _objects[slot]);
        (_labels[slot], _labels[last]) = (_labels[last], _labels[slot]);
        _ids[slot] = _ids[last];
        _patterns[slot] = _patterns[last];
        _targets[slot] = _targets[last];
        _expire[slot] = _expire[last];
        _shown[slot] = _shown[last];
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        NetworkManager network = NetworkManager.Singleton;
        if (_registered && network != null && network.CustomMessagingManager != null)
            network.CustomMessagingManager.UnregisterNamedMessageHandler(CaravanSnapshotCodec.MessageName);
        _registered = false;

        for (int i = 0; i < _objects.Length; i++)
            if (_objects[i] != null) UnityEngine.Object.Destroy(_objects[i]);
        Count = 0;
    }
}
