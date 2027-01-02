using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.ObjectControl;

namespace TheRavine.Generator
{
    public struct FireCell
    {
        public float Left;
        public float Total;
        public float Size;
        public float Wet;
        public int   Slot;
    }

    public struct FireSnapshotCell
    {
        public long Cell;
        public float Left;
        public float Total;
        public float Size;
    }

    public sealed class FireEvent : IMapEvent, IRandomTickHandler
    {
        private const float InvTerrainScale = 1f / MapGenerator.TerrainScale;
        private const float HalfCell = MapGenerator.TerrainScale * 0.5f;

        private readonly GlobalMapEvents _events;
        private readonly MapGenerator _map;
        private readonly FireRules _rules;
        private readonly float[] _sizeById;
        private readonly float[] _conductivityById;
        private readonly int _heatReach;

        private NativeHashMap<long, FireCell> _burning;
        private NativeList<long> _keys;
        private NativeList<long> _cells;
        private NativeHashSet<long> _changedChunks;
        private readonly Dictionary<long, ulong> _receivedRevisions = new();
        private readonly HashSet<long> _snapshotCells = new();
        private ulong _snapshotRevision;
        private NativeArray<float2> _windFallback;
        private WindField _wind;
        private FireView _view;
        private float _accumulator;
        private float4 _heatBounds;
        private bool _disposed;

        public FireRules Rules => _rules;
        public int BurningCount => _burning.IsCreated ? _burning.Count : 0;
        public NativeHashMap<long, FireCell>.ReadOnly Burning => _burning.AsReadOnly();
        public int Version { get; private set; }
        public ulong SnapshotRevision => _snapshotRevision;
        public bool TrackSnapshotChanges { get; set; }
        public int StepIndex { get; private set; }
        public double StepTime { get; private set; }
        public float LastStep { get; private set; }
        public float4 HeatBounds => _heatBounds;
        public bool IsDisposed => _disposed;

        public FireEvent(GlobalMapEvents events, MapGenerator map, ObjectInfoRegistry registry, FireRules rules)
        {
            _events = events;
            _map    = map;
            _rules  = rules;

            int capacity = registry != null ? registry.IdCapacity : 0;
            _sizeById = new float[math.max(capacity, 1)];
            _conductivityById = new float[math.max(capacity, 1)];
            NativeArray<CollisionShape> shapes = map.Collision != null ? map.Collision.Set.Shapes : default;
            for (int id = 0; id < capacity; id++)
            {
                ObjectInfo info = registry.Get(id);
                if (info == null) continue;
                // Only placed, non-edible crafted conductors act as lightning rods; dropped herbs and tools do not.
                if (info.IsCrafted && !info.IsFood && info.Material.conductivity > 0f)
                    _conductivityById[id] = info.Material.conductivity;
                if (!info.ObjectCanBurn) continue;
                CollisionShape shape = shapes.IsCreated && id < shapes.Length ? shapes[id] : default;
                _sizeById[id] = FireMath.Size(in shape, rules);
            }

            _heatReach = (int)math.ceil(FireMath.HeatRadius(math.max(rules.maxSize, rules.minSize), rules) * InvTerrainScale);
            _heatBounds = EmptyBounds;

            int burning = math.max(rules.maxBurning, 16);
            _burning      = new NativeHashMap<long, FireCell>(burning, Allocator.Persistent);
            _keys         = new NativeList<long>(burning, Allocator.Persistent);
            _cells        = new NativeList<long>(burning, Allocator.Persistent);
            _changedChunks = new NativeHashSet<long>(burning * 2, Allocator.Persistent);
            _windFallback = new NativeArray<float2>(1, Allocator.Persistent);
        }

        private static float4 EmptyBounds => new(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);

        public void AttachView(FireView view) => _view = view;

        public float SizeOf(int prefabId) => (uint)prefabId < (uint)_sizeById.Length ? _sizeById[prefabId] : 0f;

        public float ConductivityOf(int prefabId) => (uint)prefabId < (uint)_conductivityById.Length ? _conductivityById[prefabId] : 0f;

        public bool Accepts(int prefabId) => SizeOf(prefabId) > 0f;

        public void OnRandomTick(in RandomTickEvent e, double now)
        {
            if (_disposed || _burning.Count >= _rules.maxBurning || !(_rules.ignitionChance > 0f)) return;

            float season = FireMath.SeasonFactor(_events.SeasonValue(now), _events.IsWinter(now), _rules.seasonBias);
            if (season <= 0f) return;

            int worldX = ((Position2Int.GetX(e.Chunk) << MapGenerator.TerrainRowShift) + (e.Cell & MapGenerator.TerrainRowMask)) << MapGenerator.TerrainShift;
            int worldZ = ((Position2Int.GetY(e.Chunk) << MapGenerator.TerrainRowShift) + (e.Cell >> MapGenerator.TerrainRowShift)) << MapGenerator.TerrainShift;
            long cell = Position2Int.Pack(worldX >> MapGenerator.TerrainShift, worldZ >> MapGenerator.TerrainShift);
            if (_burning.ContainsKey(cell)) return;
            float dry = _events.Weather != null ? 1f - _events.Weather.WetnessAt(CellCenter(cell)) : 1f;
            float ignition = _rules.ignitionChance * season * dry * FireMath.IgnitionMul(WorldEntropy.Current, _rules);
            if (RavineRandom.RangeFloat() >= ignition) return;

            long packed = Position2Int.Pack(worldX, worldZ);
            if (_map.Commands.HasPendingRemove(packed)
                || !_map.TryGetObject(packed, out ObjectInstInfo inst)
                || inst.PrefabID != e.PrefabId) return;

            float size = SizeOf(inst.PrefabID);
            if (size > 0f) Ignite(cell, size);
        }

        public bool TryIgnite(long cell)
        {
            if (_disposed || _burning.ContainsKey(cell)) return false;
            if (!TryResolve(cell, out long primary, out float size)) return false;
            return !_burning.ContainsKey(primary) && Ignite(primary, size);
        }

        private bool Ignite(long cell, float size)
        {
            if (_burning.Count >= _rules.maxBurning) return false;
            float total = FireMath.BurnSeconds(size, _rules);
            if (!_burning.TryAdd(cell, new FireCell { Left = total, Total = total, Size = size, Slot = _cells.Length })) return false;
            _cells.Add(cell);
            MarkChanged(cell);
            Version++;
            return true;
        }

        private bool TryResolve(long cell, out long primary, out float size)
        {
            primary = cell;
            size = 0f;

            long packed = Position2Int.Pack(Position2Int.GetX(cell) << MapGenerator.TerrainShift, Position2Int.GetY(cell) << MapGenerator.TerrainShift);
            if (_map.Commands.HasPendingRemove(packed) || !_map.TryGetObject(packed, out ObjectInstInfo inst)) return false;

            size = SizeOf(inst.PrefabID);
            if (size <= 0f) return false;

            primary = CellOf(inst.Position.x, inst.Position.z);
            return true;
        }

        public void Step(double now, float dt)
        {
            if (_disposed) return;
            if (_burning.IsEmpty)
            {
                _accumulator = 0f;
                _heatBounds = EmptyBounds;
                return;
            }

            _accumulator += dt;
            if (_accumulator < _rules.stepInterval) return;
            float step = _accumulator;
            _accumulator = 0f;
            StepTime = now;
            Version++;

            if (_wind == null) ServiceLocator.Services.TryGet(out _wind);
            WeatherEvent weather = _events.Weather;
            WindSampler sampler = WindField.Read(_wind, weather, (float)now, _windFallback);

            _keys.Clear();
            foreach (var kv in _burning) _keys.Add(kv.Key);

            WorldCommandBuffer commands = _map.Commands;
            float4 bounds = EmptyBounds;
            for (int k = 0; k < _keys.Length; k++)
            {
                long cell = _keys[k];
                if (!_burning.TryGetValue(cell, out FireCell fire)) continue;

                long packed = Position2Int.Pack(
                    Position2Int.GetX(cell) << MapGenerator.TerrainShift,
                    Position2Int.GetY(cell) << MapGenerator.TerrainShift);

                if (commands.HasPendingRemove(packed)
                    || !_map.TryGetObject(packed, out ObjectInstInfo inst)
                    || SizeOf(inst.PrefabID) <= 0f)
                {
                    Extinguish(cell, fire.Slot);
                    continue;
                }

                float2 center = CellCenter(cell);
                float rain = weather != null ? weather.RainAt(center) : 0f;
                if (rain > 0f)
                {
                    fire.Wet += rain * step;
                    if (fire.Wet >= FireMath.QuenchNeed(fire.Size, _rules))
                    {
                        Extinguish(cell, fire.Slot);
                        continue;
                    }
                }

                fire.Left -= step * FireMath.BurnRate(rain, _rules);
                if (fire.Left <= 0f)
                {
                    commands.Push(new WorldCommand
                    {
                        Kind = WorldCommand.Remove,
                        Pos = packed,
                        PrefabId = inst.PrefabID,
                        ExpectedPrefabId = inst.PrefabID,
                        PublishResult = 1
                    });
                    Extinguish(cell, fire.Slot);
                    continue;
                }

                _burning[cell] = fire;
                MarkChanged(cell);
                Spread(cell, fire.Size, center, rain, weather, in sampler);

                float radius = FireMath.HeatRadius(fire.Size, _rules);
                bounds.xy = math.min(bounds.xy, center - radius);
                bounds.zw = math.max(bounds.zw, center + radius);
            }

            _heatBounds = bounds;
            LastStep = step;
            StepIndex++;
        }

        private void Extinguish(long cell, int slot)
        {
            _burning.Remove(cell);
            MarkChanged(cell);
            _cells.RemoveAtSwapBack(slot);
            if (slot >= _cells.Length) return;

            long moved = _cells[slot];
            FireCell movedFire = _burning[moved];
            movedFire.Slot = slot;
            _burning[moved] = movedFire;
        }

        private static long ChunkOf(long cell) =>
            Position2Int.Pack(Position2Int.GetX(cell) >> MapGenerator.TerrainRowShift, Position2Int.GetY(cell) >> MapGenerator.TerrainRowShift);

        private void MarkChanged(long cell)
        {
            _snapshotRevision++;
            if (TrackSnapshotChanges) _changedChunks.Add(ChunkOf(cell));
        }

        public int CopyChangedChunks(long[] buffer)
        {
            int count = 0;
            foreach (long chunk in _changedChunks)
            {
                if (count >= buffer.Length) return -1;
                buffer[count++] = chunk;
            }
            return count;
        }

        public void ClearChangedChunks() => _changedChunks.Clear();

        public int CopyAllSnapshots(FireSnapshotCell[] buffer)
        {
            if (buffer == null || buffer.Length < _cells.Length) return -1;
            for (int i = 0; i < _cells.Length; i++)
            {
                long key = _cells[i];
                FireCell fire = _burning[key];
                buffer[i] = new FireSnapshotCell { Cell = key, Left = fire.Left, Total = fire.Total, Size = fire.Size };
            }
            return _cells.Length;
        }

        public int CopyChunkSnapshot(long chunk, FireSnapshotCell[] buffer)
        {
            int count = 0;
            for (int i = 0; i < _cells.Length; i++)
            {
                long key = _cells[i];
                if (ChunkOf(key) != chunk) continue;
                if (count >= buffer.Length) return -1;
                FireCell fire = _burning[key];
                buffer[count++] = new FireSnapshotCell { Cell = key, Left = fire.Left, Total = fire.Total, Size = fire.Size };
            }
            return count;
        }

        public bool HasSnapshotRevision(long chunk, ulong revision) =>
            _receivedRevisions.TryGetValue(chunk, out ulong current) && current == revision;

        public bool ApplyChunkSnapshot(long chunk, ulong revision, FireSnapshotCell[] cells, int count)
        {
            if (_disposed || cells == null || count < 0 || count > cells.Length ||
                count > ChunkData.TerrainCells) return false;
            if (_receivedRevisions.TryGetValue(chunk, out ulong previous) && revision <= previous) return false;

            _snapshotCells.Clear();
            for (int i = 0; i < count; i++)
            {
                FireSnapshotCell cell = cells[i];
                if (ChunkOf(cell.Cell) != chunk || !_snapshotCells.Add(cell.Cell) ||
                    !math.isfinite(cell.Left) || !math.isfinite(cell.Total) || !math.isfinite(cell.Size) ||
                    cell.Left <= 0f || cell.Total < cell.Left || cell.Size <= 0f) return false;
            }

            for (int i = _cells.Length - 1; i >= 0; i--)
            {
                long key = _cells[i];
                if (ChunkOf(key) == chunk) RemoveReplica(key, i);
            }
            for (int i = 0; i < count; i++)
            {
                FireSnapshotCell cell = cells[i];
                _burning.Add(cell.Cell, new FireCell { Left = cell.Left, Total = cell.Total, Size = cell.Size, Slot = _cells.Length });
                _cells.Add(cell.Cell);
            }
            _receivedRevisions[chunk] = revision;
                StepTime = SimulationClock.TimeD;
            Version++;
            return true;
        }

        public void ResetSnapshots()
        {
            if (_disposed) return;
            _burning.Clear();
            _cells.Clear();
            _receivedRevisions.Clear();
            Version++;
        }

        public void UnloadSnapshot(long chunk)
        {
            if (_disposed) return;
            _receivedRevisions.Remove(chunk);
            bool changed = false;
            for (int i = _cells.Length - 1; i >= 0; i--)
            {
                long key = _cells[i];
                if (ChunkOf(key) != chunk) continue;
                RemoveReplica(key, i);
                changed = true;
            }
            if (changed) Version++;
        }

        private void RemoveReplica(long cell, int slot)
        {
            _burning.Remove(cell);
            _cells.RemoveAtSwapBack(slot);
            if (slot >= _cells.Length) return;
            long moved = _cells[slot];
            FireCell fire = _burning[moved];
            fire.Slot = slot;
            _burning[moved] = fire;
        }

        private void Spread(long cell, float size, float2 center, float rain, WeatherEvent weather, in WindSampler sampler)
        {
            float entropy = WorldEntropy.Current;
            float2 wind = math.normalizesafe(sampler.Sample(center));
            float reach = FireMath.SpreadReach(size, _rules) * FireMath.SpreadReachMul(entropy, _rules);
            int attempts = math.max(1, (int)math.round(FireMath.SpreadAttempts(size, _rules) * FireMath.SpreadAttemptsMul(entropy, _rules)));
            float spreadMul = FireMath.SpreadChanceMul(entropy, _rules);
            int x = Position2Int.GetX(cell);
            int z = Position2Int.GetY(cell);

            for (int a = 0; a < attempts; a++)
            {
                if (_burning.Count >= _rules.maxBurning) return;

                math.sincos(RavineRandom.RangeFloat() * (2f * math.PI), out float s, out float c);
                float distance = math.max(1f, reach * math.sqrt(RavineRandom.RangeFloat()));
                int2 offset = (int2)math.round(new float2(c, s) * distance);
                if (offset.x == 0 && offset.y == 0) continue;

                long target = Position2Int.Pack(x + offset.x, z + offset.y);
                if (_burning.ContainsKey(target)) continue;
                if (!TryResolve(target, out long primary, out float targetSize)) continue;
                if (primary != target && _burning.ContainsKey(primary)) continue;

                float2 dir = offset;
                float length = math.length(dir);
                float chance = _rules.spreadChance * spreadMul * FireMath.SpreadFalloff(length, reach)
                             * math.max(0f, 1f + _rules.windBias * math.dot(wind, dir / length));
                if (weather != null)
                    chance *= FireMath.RainDamp(rain, weather.WetnessAt(CellCenter(primary)), _rules);
                if (RavineRandom.RangeFloat() < chance) Ignite(primary, targetSize);
            }
        }

        public float HeatDamageAt(float2 p)
        {
            if (_disposed || _burning.IsEmpty) return 0f;
            float4 b = _heatBounds;
            if (p.x < b.x || p.y < b.y || p.x > b.z || p.y > b.w) return 0f;

            int cx = (int)math.floor(p.x * InvTerrainScale);
            int cz = (int)math.floor(p.y * InvTerrainScale);
            long span = 2L * _heatReach + 1L;
            if (_cells.Length < span * span)
                return HeatDamageFromCells(p, cx, cz);

            float best = 0f;

            for (int dz = -_heatReach; dz <= _heatReach; dz++)
            for (int dx = -_heatReach; dx <= _heatReach; dx++)
            {
                long cell = Position2Int.Pack(cx + dx, cz + dz);
                if (!_burning.TryGetValue(cell, out FireCell fire)) continue;

                float cover = FireMath.HeatCover(math.distance(p, CellCenter(cell)), FireMath.HeatRadius(fire.Size, _rules));
                if (cover <= best) continue;
                best = cover;
                if (best >= 1f) return _rules.damagePerSecond;
            }

            return best * _rules.damagePerSecond;
        }

        private float HeatDamageFromCells(float2 p, int cx, int cz)
        {
            float best = 0f;
            for (int i = 0; i < _cells.Length; i++)
            {
                long cell = _cells[i];
                int x = Position2Int.GetX(cell);
                int z = Position2Int.GetY(cell);
                if (x < cx - _heatReach || x > cx + _heatReach || z < cz - _heatReach || z > cz + _heatReach) continue;

                FireCell fire = _burning[cell];
                float cover = FireMath.HeatCover(math.distance(p, CellCenter(cell)), FireMath.HeatRadius(fire.Size, _rules));
                if (cover <= best) continue;
                best = cover;
                if (best >= 1f) return _rules.damagePerSecond;
            }
            return best * _rules.damagePerSecond;
        }

        public bool TryFindNearestBurning(float2 p, int radiusCells, out float2 center, out float distance)
        {
            if (_disposed)
            {
                center   = default;
                distance = -1f;
                return false;
            }
            long span = 2L * radiusCells + 1L;
            if (radiusCells > 0 && _cells.Length < span * span)
                return FindNearestBurningDense(_cells.AsArray(), p, radiusCells, out center, out distance);
            return FindNearestBurning(_burning.AsReadOnly(), p, radiusCells, out center, out distance);
        }

        // How much burns around: cells weighted by the closeness to p, and their weighted centre.
        public float BlazeAround(float2 p, float radius, out float2 center)
        {
            center = p;
            if (_disposed || !(radius > 0f)) return 0f;
            return Blaze(_cells.AsArray(), p, radius, out center);
        }

        public static float Blaze(NativeArray<long> cells, float2 p, float radius, out float2 center)
        {
            float weight = 0f;
            float2 sum = float2.zero;
            float limit = radius * radius;
            for (int i = 0; i < cells.Length; i++)
            {
                float2 c = CellCenter(cells[i]);
                float d2 = math.distancesq(p, c);
                if (d2 >= limit) continue;
                float w = 1f - math.sqrt(d2) / radius;
                weight += w;
                sum += c * w;
            }
            center = weight > 0f ? sum / weight : p;
            return weight;
        }

        public static bool FindNearestBurningDense(NativeArray<long> cells, float2 p, int radiusCells,
            out float2 center, out float distance)
        {
            center   = default;
            distance = -1f;
            if (radiusCells <= 0 || cells.Length == 0) return false;

            int cx = (int)math.floor(p.x * InvTerrainScale);
            int cz = (int)math.floor(p.y * InvTerrainScale);
            float limit = radiusCells * MapGenerator.TerrainScale;
            float best  = limit * limit;
            bool found  = false;
            int bestX = 0, bestZ = 0;

            for (int i = 0; i < cells.Length; i++)
            {
                long cell = cells[i];
                int x = Position2Int.GetX(cell);
                int z = Position2Int.GetY(cell);
                if (math.abs(x - cx) > radiusCells || math.abs(z - cz) > radiusCells) continue;

                float2 c = CellCenter(cell);
                float d2 = math.distancesq(p, c);
                if (d2 > best) continue;
                if (found && d2 == best && (z < bestZ || (z == bestZ && x < bestX))) continue;
                best   = d2;
                center = c;
                found  = true;
                bestX  = x;
                bestZ  = z;
            }

            if (found) distance = math.sqrt(best);
            return found;
        }

        public static bool FindNearestBurning(NativeHashMap<long, FireCell>.ReadOnly burning, float2 p, int radiusCells,
            out float2 center, out float distance)
        {
            center   = default;
            distance = -1f;
            if (radiusCells <= 0 || burning.IsEmpty) return false;

            int cx = (int)math.floor(p.x * InvTerrainScale);
            int cz = (int)math.floor(p.y * InvTerrainScale);
            float limit = radiusCells * MapGenerator.TerrainScale;
            float best  = limit * limit;
            bool found  = false;

            for (int dz = -radiusCells; dz <= radiusCells; dz++)
            for (int dx = -radiusCells; dx <= radiusCells; dx++)
            {
                long cell = Position2Int.Pack(cx + dx, cz + dz);
                if (!burning.ContainsKey(cell)) continue;

                float2 c = CellCenter(cell);
                float d2 = math.distancesq(p, c);
                if (d2 > best) continue;
                best   = d2;
                center = c;
                found  = true;
            }

            if (found) distance = math.sqrt(best);
            return found;
        }

        public static long CellOf(float wx, float wz)
            => Position2Int.Pack((int)math.floor(wx * InvTerrainScale), (int)math.floor(wz * InvTerrainScale));

        public static float2 CellCenter(long cell)
            => new(Position2Int.GetX(cell) * MapGenerator.TerrainScale + HalfCell,
                   Position2Int.GetY(cell) * MapGenerator.TerrainScale + HalfCell);

        public void Render(Camera camera) => _view?.Render(camera);

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            _view?.Dispose();
            _view = null;
            if (_burning.IsCreated) _burning.Dispose();
            if (_keys.IsCreated) _keys.Dispose();
            if (_cells.IsCreated) _cells.Dispose();
            if (_changedChunks.IsCreated) _changedChunks.Dispose();
            if (_windFallback.IsCreated) _windFallback.Dispose();
            _wind = null;
        }
    }
}
