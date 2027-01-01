using Unity.Mathematics;
using UnityEngine;

using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;

namespace TheRavine.EntityControl
{
    // What a body stands on: the height it works at, the same for every cell around it.
    public readonly struct AimStand
    {
        private static readonly float WalkableRise = math.tan(math.radians(MapGenerator.MaxWalkableSlope));

        public readonly float2 At;
        public readonly float WorkY;
        public readonly float HeadY;
        public readonly bool OnStructure;
        private readonly float levelHeight;

        public AimStand(float2 at, float ground, float support, float headY, float levelHeight)
        {
            At = at;
            HeadY = headY;
            this.levelHeight = levelHeight;
            WorkY = LevelSpace.SnapY(ground, 0, levelHeight);
            float top = levelHeight > 0f ? math.round(support / levelHeight) * levelHeight : support;
            OnStructure = support > ground && top > WorkY;
            if (OnStructure) WorkY = top;
        }

        public static bool WithinBuildHeight(float feet, float target, float reach) =>
            math.isfinite(feet) && math.isfinite(target) && math.isfinite(reach) && math.abs(target - feet) <= reach;

        public static AimStand Of(MapGenerator map, float2 at, float feetY, float height, float radius, float stepUp)
        {
            if (!map.TrySampleHeightBilinear(at.x, at.y, out float ground)) ground = feetY;
            if (!map.SupportObstacles(at, radius, feetY, stepUp, out float support)) support = ground;
            return new AimStand(at, ground, support, feetY + height, map.Settings.levelHeight);
        }

        // On a structure the level keeps the height of the feet; on the ground it follows a slope that can be walked and keeps the height past an edge.
        public int LevelAt(MapGenerator map, long cell, ObjectInfo info, int maxLevel)
        {
            float bottom = map.PlacementY(cell, info, 0);
            float drop = WorkY - bottom;
            if (drop <= 0f) return 0;
            if (!OnStructure)
            {
                float distance = math.distance(At, new float2(Position2Int.GetX(cell), Position2Int.GetY(cell)));
                if (drop <= math.max(levelHeight, distance * WalkableRise)) return 0;
            }
            return LevelSpace.LevelOf(bottom, WorkY, levelHeight, maxLevel);
        }
    }

    public struct AimHit
    {
        public float2 Point;
        public int Level;
        public bool OnObject;
    }

    // Follows the look from the camera through the build cells in reach to the first thing the body can see as well.
    public struct AimTrace
    {
        private const float Epsilon = 1e-4f;

        public MapGenerator Map;
        public ObjectInfoRegistry Registry;
        public AimStand Stand;
        public ObjectInfo Placeable;
        public bool Placing;
        public bool Manual;
        public int Raise;
        public int MaxLevel;

        private float3 origin;
        private float3 direction;
        private float levelHeight;

        public bool TryTrace(Ray ray, float reach, out AimHit hit)
        {
            hit = default;
            origin = ray.origin;
            direction = ray.direction;
            levelHeight = Map.Settings.levelHeight;
            if (levelHeight <= 0f || !TryEnter(reach, out float t, out float end)) return false;

            const float scale = MapGenerator.BuildScale;
            float2 flat = direction.xz;
            int2 cell = (int2)math.floor((origin.xz + flat * t) * MapGenerator.InvBuildScale + 0.5f);
            int2 step = (int2)math.sign(flat);
            bool2 still = step == 0;
            float2 safe = math.select(flat, new float2(1f), still);
            float2 next = math.select(((float2)cell + 0.5f * (float2)step) * scale - origin.xz, new float2(float.PositiveInfinity), still) / safe;
            float2 stride = math.select(scale / math.abs(safe), new float2(float.PositiveInfinity), still);

            bool first = true;
            while (t < end)
            {
                float exit = math.min(math.cmin(next), end);
                long key = Position2Int.Pack(cell.x * MapGenerator.BuildScale, cell.y * MapGenerator.BuildScale);
                float floor = FloorAt(key, out int level);
                float at = CrossDown(floor, t, exit);
                if (first && HeightAt(t) <= floor) return false;

                if (!Manual && TryHitObjects(key, cell, t, math.min(exit, at), out hit)) return true;
                if (at <= exit)
                {
                    hit = new AimHit { Point = origin.xz + flat * at, Level = level };
                    return true;
                }

                first = false;
                t = exit;
                if (next.x < next.y)
                {
                    cell.x += step.x;
                    next.x += stride.x;
                }
                else
                {
                    cell.y += step.y;
                    next.y += stride.y;
                }
            }

            return false;
        }

        // The part of the look inside the circle of reach.
        private bool TryEnter(float reach, out float start, out float end)
        {
            start = 0f;
            end = float.PositiveInfinity;
            float2 from = origin.xz - Stand.At;
            float a = math.lengthsq(direction.xz);
            float c = math.lengthsq(from) - reach * reach;
            if (a < Epsilon * Epsilon) return c <= 0f;

            float b = math.dot(from, direction.xz);
            float root = b * b - a * c;
            if (root < 0f) return false;
            root = math.sqrt(root);
            start = math.max(0f, (-b - root) / a);
            end = (-b + root) / a;
            return end > start;
        }

        private float HeightAt(float t) => origin.y + direction.y * t;

        // To take a thing the look falls to the ground; to put one it stops at the height the body works at.
        private float FloorAt(long key, out int level)
        {
            level = 0;
            if (!Placing && !Manual) return Map.GetRealPosition(key).y;
            level = math.clamp(Stand.LevelAt(Map, key, Placeable, MaxLevel) + Raise, 0, MaxLevel);
            return Map.PlacementY(key, Placeable, level);
        }

        private float CrossDown(float y, float from, float to)
        {
            if (HeightAt(from) <= y) return from;
            if (direction.y >= 0f) return float.PositiveInfinity;
            float t = (y - origin.y) / direction.y;
            return t <= to ? t : float.PositiveInfinity;
        }

        private bool TryHitObjects(long key, int2 cell, float from, float to, out AimHit hit)
        {
            hit = default;
            float best = float.PositiveInfinity;
            TryHitLevel(key, cell, 0, from, to, ref best, ref hit);

            if (!Map.HasRoofAt(key)) return best < float.PositiveInfinity;

            float bottom = Map.PlacementY(key, null, 0);
            float a = HeightAt(from);
            float b = float.IsPositiveInfinity(to) ? a : HeightAt(to);
            int low = (int)math.clamp(math.floor((math.min(a, b) - bottom) / levelHeight - Epsilon), 1f, ObjectInfo.MaxLevels);
            int high = (int)math.clamp(math.floor((math.max(a, b) - bottom) / levelHeight + Epsilon), 0f, ObjectInfo.MaxLevels - 1);
            for (int level = low; level <= high; level++)
                TryHitLevel(key, cell, level, from, to, ref best, ref hit);
            return best < float.PositiveInfinity;
        }

        private void TryHitLevel(long key, int2 cell, int level, float from, float to, ref float best, ref AimHit hit)
        {
            if (!Map.TryGetObject(key, level, out ObjectInstInfo inst)) return;
            ObjectInfo info = Registry.Get(inst.PrefabID);
            if (info == null || (Placing ? !IsBlock(info) : info.InventoryItemInfo == null && !info.CanGather)) return;

            float2 centre = cell * MapGenerator.BuildScale;
            CollisionShape shape = info.BakeCollision(MapGenerator.BuildScale, levelHeight);
            if (shape.Kind == CollisionKind.None)
            {
                float lying = inst.Position.y;
                if (direction.y >= 0f || lying >= Stand.HeadY) return;
                float t = (lying - origin.y) / direction.y;
                if (t < from - Epsilon || t > to + Epsilon || t >= best) return;
                best = t;
                hit = new AimHit { Point = centre, Level = level, OnObject = true };
                return;
            }

            float3 min = new float3(inst.Position.x + shape.Offset.x - shape.Half.x, inst.Position.y + shape.Bottom, inst.Position.z + shape.Offset.y - shape.Half.y);
            float3 max = new float3(inst.Position.x + shape.Offset.x + shape.Half.x, min.y + shape.Height, inst.Position.z + shape.Offset.y + shape.Half.y);
            if (!TryEnterBox(min, max, out float enter, out int axis)) return;
            if (enter < from - Epsilon || enter > to + Epsilon || enter >= best) return;

            float side = direction[axis] > 0f ? -1f : 1f;
            int2 beside = cell;
            float slotY;
            if (axis == 1)
            {
                if (side < 0f || max.y >= Stand.HeadY) return;
                slotY = max.y;
            }
            else
            {
                float face = side > 0f ? max[axis] : min[axis];
                float body = axis == 0 ? Stand.At.x : Stand.At.y;
                if ((body - face) * side <= 0f) return;
                if (axis == 0) beside.x += (int)side;
                else beside.y += (int)side;
                slotY = min.y + math.floor((HeightAt(enter) - min.y) / levelHeight + Epsilon) * levelHeight;
            }

            long besideKey = Position2Int.Pack(beside.x * MapGenerator.BuildScale, beside.y * MapGenerator.BuildScale);
            if (IsCovered(besideKey, slotY)) return;

            if (Placing)
            {
                float bottom = Map.PlacementY(besideKey, Placeable, 0);
                if (math.round((slotY - bottom) / levelHeight) > MaxLevel) return;
                level = LevelSpace.LevelOf(bottom, slotY, levelHeight, MaxLevel);
                centre = beside * MapGenerator.BuildScale;
            }

            best = enter;
            hit = new AimHit { Point = centre, Level = level, OnObject = true };
        }

        private bool TryEnterBox(float3 min, float3 max, out float enter, out int axis)
        {
            enter = float.NegativeInfinity;
            axis = 0;
            float leave = float.PositiveInfinity;
            for (int i = 0; i < 3; i++)
            {
                if (math.abs(direction[i]) < 1e-8f)
                {
                    if (origin[i] < min[i] || origin[i] > max[i]) return false;
                    continue;
                }

                float a = (min[i] - origin[i]) / direction[i];
                float b = (max[i] - origin[i]) / direction[i];
                if (math.min(a, b) > enter)
                {
                    enter = math.min(a, b);
                    axis = i;
                }
                leave = math.min(leave, math.max(a, b));
            }
            return enter >= 0f && enter < leave;
        }

        // A face with a block against it is inside a wall or a roof, nobody sees it.
        private bool IsCovered(long key, float y)
        {
            float bottom = Map.PlacementY(key, null, 0);
            int level = (int)math.round((y - bottom) / levelHeight);
            return Map.TryGetObject(key, level, out ObjectInstInfo inst) && IsBlock(Registry.Get(inst.PrefabID));
        }

        private static bool IsBlock(ObjectInfo info) => info != null && info.BuildGrid && info.CollisionKind == CollisionKind.Box;
    }
}
