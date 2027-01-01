using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Mathematics;

namespace TheRavine.Generator
{
    [StructLayout(LayoutKind.Sequential)]
    public struct CloudInstance
    {
        // xyz: centre of the base in the world at the time of the build, w: diameter.
        public float4 Place;
        // x: world units per mesh unit of height, y: turn, z: archetype, w: darkness of a storm cloud, -1 for a fair one.
        public float4 Shape;
        // xy: velocity besides the common motion of the clouds, from the local wind.
        public float4 Motion;
    }

    // The local wind bends the grid of fair clouds. It is drawn one step late: from the bend of the last step
    // to the bend of this one, so a cloud never jumps when the field is solved again.
    public struct CloudBend
    {
        public AirGrid Before;
        public AirGrid Now;
        // Way of the clouds over the last step, and since it.
        public float2 Travel;
        public float2 Drift;
        public float Distance;
        public float Step;
        public float Since;

        public readonly float2 At(float2 place, out float2 velocity)
        {
            velocity = float2.zero;
            if (Now.Side == 0 || !(Step > 0f)) return float2.zero;

            float2 stepped = place - Drift;
            float2 from = Before.At(stepped - Travel) * Distance;
            velocity = (Now.At(stepped) * Distance - from) / Step;
            return from + velocity * Since;
        }
    }

    public struct CloudStorm
    {
        public float2 Position;
        public float2 Velocity;
        public float Radius;
        public float Envelope;
        public float Darkness;
        public uint Seed;
    }

    public struct CloudFieldInput
    {
        // Airspace is the world minus this offset: a fair cloud keeps its airspace position for life.
        public double2 Offset;
        public float3 Eye;
        public float Cover;
        public float Clumping;
        public float Size;
        public float Wisps;
        public float LowY;
        public float MiddleY;
        public float LowThickness;
        public float MiddleThickness;
        public float CloudSpread;
        public float StormScale;
        public float StormHeight;
        public CloudBend Bend;
    }

    // Which clouds exist around the eye, sorted back to front and split into draw groups. No graphics objects.
    public sealed class CloudField : IDisposable
    {
        public const float RebuildCell = 512f;

        private const float LowCell = 2400f;
        private const float MiddleCell = 3800f;
        private const float WispCellShare = 0.3f;
        private const float WispPresence = 0.55f;
        private const float PresenceBand = 0.1f;
        private const float EdgeStart = 0.7f;
        private const float NearLod = 3000f;
        private const float MidLod = 6000f;
        private const int StormPieces = 3;
        private const int Layers = 2;

        // A group is one draw: the farther layer first, inside a layer the coarse LODs first.
        public const int GroupCount = Layers * CloudMeshBuilder.LodCount;

        private struct Entry
        {
            public float Distance;
            // 0 for the layer drawn first.
            public int Layer;
            // Order of equal distances: the pieces of a storm share one distance and never swap.
            public int Piece;
            public CloudInstance Instance;
        }

        private struct FarFirst : IComparer<Entry>
        {
            public int Compare(Entry a, Entry b)
            {
                if (a.Layer != b.Layer) return a.Layer.CompareTo(b.Layer);
                int far = b.Distance.CompareTo(a.Distance);
                return far != 0 ? far : a.Piece.CompareTo(b.Piece);
            }
        }

        private NativeArray<Entry> _entries;
        private NativeArray<CloudInstance> _instances;
        private NativeArray<float2> _shapes;
        private readonly float _radius;
        private int _count;
        private readonly int[] _groupStart = new int[GroupCount + 1];

        public int Count => _count;
        public int Capacity => _instances.Length;
        public float Radius => _radius;
        public NativeArray<CloudInstance> Instances => _instances;

        // The index of an instance is its rank: a higher one is always drawn over a lower one.
        public static int GroupLod(int group) => CloudMeshBuilder.LodCount - 1 - group % CloudMeshBuilder.LodCount;
        public int GroupStart(int group) => _groupStart[group];
        public int GroupSize(int group) => _groupStart[group + 1] - _groupStart[group];

        public CloudField(float radius, int maxStorms, NativeArray<float2> shapes)
        {
            _radius = math.max(radius, RebuildCell);
            _shapes = new NativeArray<float2>(shapes, Allocator.Persistent);

            int capacity = math.max(maxStorms, 0) * StormPieces
                         + Cells(LowCell) + Cells(LowCell * WispCellShare)
                         + Cells(MiddleCell) + Cells(MiddleCell * WispCellShare);
            _entries = new NativeArray<Entry>(capacity, Allocator.Persistent);
            _instances = new NativeArray<CloudInstance>(capacity, Allocator.Persistent);
        }

        private float Reach => _radius + RebuildCell * 1.5f;

        private int Cells(float cell)
        {
            int side = (int)math.floor(2f * Reach / cell) + 2;
            return side * side;
        }

        // Cirrus noise repeats over this distance along and across its fixed fibre axis.
        public const float CirrusPeriod = 38400f;
        public static readonly float2 CirrusAxis = new(0.94f, 0.34117f);

        public static float2 CirrusShift(double2 offset)
        {
            double2 axis = math.normalize((double2)CirrusAxis);
            double2 along = new double2(math.dot(offset, axis), math.dot(offset, new double2(-axis.y, axis.x)));
            return (float2)(along - math.floor(along / CirrusPeriod) * CirrusPeriod);
        }

        public static int StormArchetype(uint seed)
        {
            var random = Unity.Mathematics.Random.CreateFromIndex(seed & 0x7FFFFFFFu);
            return CloudMeshBuilder.FirstStorm + random.NextInt(CloudMeshBuilder.StormCount);
        }

        public static float EdgeScale(float distance, float radius)
            => 1f - math.smoothstep(radius * EdgeStart, radius, distance);

        public static float StormGrowth(float envelope) => math.sqrt(math.saturate(envelope));

        public static float StormRadius(float cellRadius, float envelope, float spread, float scale)
            => cellRadius * spread * scale * StormGrowth(envelope);

        public static float LayerCover(float fair, int layer)
        {
            float cover = fair * (1f - 0.12f * layer);
            return math.saturate(cover + cover * (1f - cover) * 0.32f);
        }

        public static int2 RebuildKey(float2 eye, double2 offset)
            => (int2)math.floor(((double2)eye - offset) / RebuildCell);

        public void Build(in CloudFieldInput input, NativeArray<CloudStorm> storms, int stormCount)
        {
            _count = 0;
            for (int i = 0; i < stormCount; i++) AddStorm(in input, storms[i]);

            if (input.Cover > 0f)
            {
                for (int layer = 0; layer < 2; layer++)
                {
                    float cell = layer == 0 ? LowCell : MiddleCell;
                    float cover = LayerCover(input.Cover, layer);
                    AddGrid(in input, storms, stormCount, layer, false, cell, cover);
                    AddGrid(in input, storms, stormCount, layer, true, cell * WispCellShare, cover);
                }
            }

            _entries.GetSubArray(0, _count).Sort(new FarFirst());
            Array.Clear(_groupStart, 0, _groupStart.Length);
            for (int i = 0; i < _count; i++)
            {
                Entry entry = _entries[i];
                _instances[i] = entry.Instance;
                int step = entry.Distance >= MidLod ? 0 : entry.Distance >= NearLod ? 1 : 2;
                _groupStart[entry.Layer * CloudMeshBuilder.LodCount + step + 1]++;
            }
            for (int g = 0; g < GroupCount; g++) _groupStart[g + 1] += _groupStart[g];
        }

        // From below the middle layer the lower one covers it, from above the other way round.
        private static int LayerOrder(in CloudFieldInput input, int layer)
            => input.Eye.y < input.MiddleY ? 1 - layer : layer;

        // Distance to the surface rather than to the centre, so a small cloud before a large one stays in front.
        private static float SurfaceDistance(float3 eye, float3 at, float diameter)
            => math.distance(eye, at) - diameter * 0.5f;

        private void AddGrid(in CloudFieldInput input, NativeArray<CloudStorm> storms, int stormCount,
            int layer, bool wisp, float cell, float cover)
        {
            float presence = wisp ? input.Wisps * WispPresence : cover;
            if (presence <= 0f) return;

            float y = layer == 0 ? input.LowY : input.MiddleY;
            float thickness = layer == 0 ? input.LowThickness : input.MiddleThickness;
            float scale = wisp
                ? math.lerp(0.7f, 1.1f, cover)
                : math.lerp(0.8f, 1.3f, cover) * input.Size * math.lerp(0.75f, 1.15f, input.Clumping);

            double2 eye = (double2)input.Eye.xz - input.Offset;
            float reach = Reach;
            int2 min = (int2)math.floor((eye - reach) / cell);
            int2 max = (int2)math.floor((eye + reach) / cell);

            for (int cz = min.y; cz <= max.y; cz++)
            for (int cx = min.x; cx <= max.x; cx++)
            {
                var random = Unity.Mathematics.Random.CreateFromIndex(
                    math.hash(new int4(cx, cz, layer, wisp ? 1 : 0)) & 0x7FFFFFFFu);
                float2 jitter = random.NextFloat2(0.2f, 0.8f);
                float grow = math.saturate((presence - random.NextFloat() * (1f - PresenceBand)) / PresenceBand);
                if (grow <= 0f) continue;

                float size = random.NextFloat();
                float yaw = random.NextFloat(math.PI * 2f);
                int archetype = wisp
                    ? CloudMeshBuilder.FirstWisp + random.NextInt(CloudMeshBuilder.WispCount)
                    : random.NextInt(CloudMeshBuilder.FairCount);

                double2 world = (new double2(cx, cz) + (double2)jitter) * cell + input.Offset;
                float2 at = (float2)world;
                at += input.Bend.At(at, out float2 velocity);
                if (math.distance(at, input.Eye.xz) > reach) continue;

                float ratio = wisp ? math.lerp(0.16f, 0.34f, size) : math.lerp(0.28f, 0.52f, size);
                float diameter = 2f * ratio * cell * scale * grow;
                diameter *= StormShare(in input, storms, stormCount, at, diameter * 0.5f);
                if (diameter <= 1f || _count >= _instances.Length) continue;

                float yScale = math.min(diameter, thickness / _shapes[archetype].x);
                float3 place = new float3(at.x, y, at.y);
                Add(SurfaceDistance(input.Eye, place, diameter), LayerOrder(in input, layer), 0,
                    place, diameter, yScale, yaw, archetype, -1f, velocity);
            }
        }

        // Fair clouds inside a storm footprint shrink away. Both move together, so only the storm's growth changes it.
        private static float StormShare(in CloudFieldInput input, NativeArray<CloudStorm> storms, int stormCount,
            float2 at, float radius)
        {
            float share = 1f;
            for (int i = 0; i < stormCount; i++)
            {
                CloudStorm storm = storms[i];
                float footprint = StormRadius(storm.Radius, storm.Envelope, input.CloudSpread, input.StormScale);
                if (footprint <= 0f) continue;

                float distance = math.distance(at, storm.Position);
                share = math.min(share, math.smoothstep(footprint * 0.8f, footprint + radius * 0.5f, distance));
            }
            return share;
        }

        private void AddStorm(in CloudFieldInput input, in CloudStorm storm)
        {
            float footprint = StormRadius(storm.Radius, storm.Envelope, input.CloudSpread, input.StormScale);
            if (footprint <= 1f || math.distance(storm.Position, input.Eye.xz) > Reach + footprint) return;

            float height = input.StormHeight * StormGrowth(storm.Envelope);
            var random = Unity.Mathematics.Random.CreateFromIndex(storm.Seed & 0x7FFFFFFFu);

            int main = StormArchetype(storm.Seed);
            float angle = random.NextFloat(math.PI * 2f);
            float3 centre = new float3(storm.Position.x, input.LowY, storm.Position.y);
            float distance = SurfaceDistance(input.Eye, centre, footprint * 2f);
            int layer = LayerOrder(in input, 0);
            if (_count < _instances.Length)
                Add(distance, layer, 0, centre, footprint * 2f,
                    height / _shapes[main].x, angle, main, storm.Darkness, storm.Velocity);

            for (int side = 0; side < StormPieces - 1 && _count < _instances.Length; side++)
            {
                float turn = angle + side * math.PI + random.NextFloat(-0.6f, 0.6f);
                float2 at = storm.Position + new float2(math.cos(turn), math.sin(turn)) * (footprint * 0.4f);
                int archetype = random.NextInt(CloudMeshBuilder.FairCount);
                float diameter = footprint * 1.1f;
                float yScale = math.min(diameter, height * 0.45f / _shapes[archetype].x);
                Add(distance, layer, side + 1, new float3(at.x, input.LowY, at.y), diameter, yScale, turn, archetype,
                    storm.Darkness, storm.Velocity);
            }
        }

        private void Add(float distance, int layer, int piece, float3 at, float diameter, float yScale, float yaw,
            int archetype, float darkness, float2 velocity)
        {
            _entries[_count++] = new Entry
            {
                Distance = distance,
                Layer = layer,
                Piece = piece,
                Instance = new CloudInstance
                {
                    Place = new float4(at, diameter),
                    Shape = new float4(yScale, yaw, archetype, darkness),
                    Motion = new float4(velocity, 0f, 0f)
                }
            };
        }

        public void Dispose()
        {
            if (_entries.IsCreated) _entries.Dispose();
            if (_instances.IsCreated) _instances.Dispose();
            if (_shapes.IsCreated) _shapes.Dispose();
        }
    }
}
