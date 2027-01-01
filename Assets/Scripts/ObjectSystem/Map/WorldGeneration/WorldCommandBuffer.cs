using System;
using Unity.Collections;
using UnityEngine;
using Unity.Mathematics;

using TheRavine.Extensions;
using TheRavine.ObjectControl;

namespace TheRavine.Generator
{
    public struct WorldCommand
    {
        public const byte Remove = 0;
        public const byte Add = 1;
        public const int NoExpectation = -1;
        public const int NoStamp = 0;

        public byte Kind;
        public long Pos;
        public int PrefabId;
        public int Amount;
        public int ExpectedPrefabId;
        public int ExpectedStamp;
        public byte Levels;
        public byte BaseLevel;
        public byte PublishResult;
    }

    public sealed class WorldCommandStats
    {
        public int AddApplied, AddRejected;
        public int RemoveApplied, RemoveStale, RemoveNoEffect;
    }

    public interface IWorldCommandTarget
    {
        bool TryGetObject(long worldPos, out ObjectInstInfo info);
        bool RemoveObject(long worldPos);
        bool TryAddObject(long worldPos, Vector3 realPos, int prefabID, int amount, ReadOnlySpan<Vector2Int> additionalWorldCells, int levels);
        Vector3 GetRealPosition(long worldPos);

        bool TryGetObject(long worldPos, int level, out ObjectInstInfo info)
        {
            if (level == 0) return TryGetObject(worldPos, out info);
            info = default;
            return false;
        }

        bool RemoveObject(long worldPos, int level) => level == 0 && RemoveObject(worldPos);

        bool TryAddObject(long worldPos, Vector3 realPos, int prefabID, int amount, ReadOnlySpan<Vector2Int> additionalWorldCells, int levels, int baseLevel) =>
            baseLevel == 0 && TryAddObject(worldPos, realPos, prefabID, amount, additionalWorldCells, levels);
    }

    public sealed class WorldCommandBuffer
    {
        private const int CompactThreshold = 1024;

        private struct PendingCell
        {
            public int Count;
            public int Stamp;
        }

        private NativeList<WorldCommand> commands;
        private NativeHashMap<long, PendingCell> pendingRemoves;
        private int head;

        public WorldCommandBuffer(int capacity)
        {
            commands = new NativeList<WorldCommand>(capacity, Allocator.Persistent);
            pendingRemoves = new NativeHashMap<long, PendingCell>(capacity, Allocator.Persistent);
        }

        public int Count => commands.Length - head;
        public bool IsCreated => commands.IsCreated;

        public void Push(in WorldCommand command)
        {
            if (command.Kind != WorldCommand.Remove)
            {
                commands.Add(command);
                return;
            }

            long cell = CellKey(command.Pos);
            if (!pendingRemoves.TryGetValue(cell, out PendingCell pending)) pending.Stamp = 1;
            pending.Count++;
            pendingRemoves[cell] = pending;

            WorldCommand stamped = command;
            stamped.ExpectedStamp = pending.Stamp;
            commands.Add(stamped);
        }

        public bool HasPendingRemove(long worldPos) => pendingRemoves.ContainsKey(CellKey(worldPos));

        public bool HasAnyPendingRemove => pendingRemoves.IsCreated && !pendingRemoves.IsEmpty;

        public void Touch(long worldPos) => TouchCell(CellKey(worldPos));

        public void TouchCell(long cell)
        {
            if (!HasAnyPendingRemove || !pendingRemoves.TryGetValue(cell, out PendingCell pending)) return;
            pending.Stamp++;
            pendingRemoves[cell] = pending;
        }

        public void TouchTerrainCell(long terrainCell)
        {
            if (!HasAnyPendingRemove) return;
            int bx = Position2Int.GetX(terrainCell) << MapGenerator.BuildSubShift;
            int bz = Position2Int.GetY(terrainCell) << MapGenerator.BuildSubShift;
            for (int s = 0; s < MapGenerator.BuildPerTerrain; s++)
                TouchCell(Position2Int.Pack(bx + s % MapGenerator.BuildSub, bz + s / MapGenerator.BuildSub));
        }

        private bool StampMatches(long worldPos, int stamp) =>
            pendingRemoves.TryGetValue(CellKey(worldPos), out PendingCell pending) && pending.Stamp == stamp;

        private static long CellKey(long worldPos) => MapGenerator.BuildCellOf(worldPos);

        private void ReleasePendingRemove(long worldPos)
        {
            long cell = CellKey(worldPos);
            if (!pendingRemoves.TryGetValue(cell, out PendingCell pending)) return;

            if (pending.Count <= 1) pendingRemoves.Remove(cell);
            else
            {
                pending.Count--;
                pendingRemoves[cell] = pending;
            }
        }

        public int Apply(IWorldCommandTarget target, long deadline, WorldCommandStats stats, Action<WorldCommand> applied = null)
        {
            int processed = 0;
            while (head < commands.Length)
            {
                WorldCommand command = commands[head++];
                if (ApplyOne(target, in command, stats, this) && command.PublishResult != 0) applied?.Invoke(command);
                if (command.Kind == WorldCommand.Remove) ReleasePendingRemove(command.Pos);
                processed++;

                if (FrameBudget.Expired(deadline)) break;
            }

            if (head == commands.Length)
            {
                commands.Clear();
                head = 0;
            }
            else if (head >= CompactThreshold && head * 2 >= commands.Length)
            {
                commands.RemoveRange(0, head);
                head = 0;
            }

            return processed;
        }

        public static bool ApplyOne(IWorldCommandTarget target, in WorldCommand command, WorldCommandStats stats, WorldCommandBuffer stamps = null)
        {
            if (command.Kind == WorldCommand.Remove)
            {
                if (command.ExpectedStamp != WorldCommand.NoStamp
                    && (stamps == null || !stamps.StampMatches(command.Pos, command.ExpectedStamp)))
                {
                    stats.RemoveStale++;
                    return false;
                }

                if (command.ExpectedPrefabId != WorldCommand.NoExpectation
                    && (!target.TryGetObject(command.Pos, command.BaseLevel, out ObjectInstInfo current) || current.PrefabID != command.ExpectedPrefabId))
                {
                    stats.RemoveStale++;
                    return false;
                }

                if (target.RemoveObject(command.Pos, command.BaseLevel))
                {
                    stats.RemoveApplied++;
                    return true;
                }

                stats.RemoveNoEffect++;
                return false;
            }

            if (target.TryAddObject(
                    command.Pos,
                    target.GetRealPosition(command.Pos),
                    command.PrefabId,
                    command.Amount,
                    default,
                    Math.Max((int)command.Levels, 1),
                    command.BaseLevel))
            {
                stats.AddApplied++;
                return true;
            }

            stats.AddRejected++;
            return false;
        }

        public void Dispose()
        {
            if (commands.IsCreated) commands.Dispose();
            if (pendingRemoves.IsCreated) pendingRemoves.Dispose();
        }
    }

    public enum WorldEditResult : byte
    {
        Ok = 0,
        NoObject = 1,
        NotPickable = 2,
        UnknownObject = 3,
        NotPlaceable = 4,
        Rejected = 5,
        Refused = 6,
        NotOwned = 7,
        NeedsTool = 8,
        // The unit was flawed and did not survive being put down: it is spent and nothing stands.
        FellApart = 9,
        Supported = 10,
        InvalidAppearance = 11
    }

    public interface IBlueprintStock
    {
        int StockOf(int objectId);
    }

    public readonly struct UnlimitedStock : IBlueprintStock
    {
        public int StockOf(int objectId) => int.MaxValue;
    }

    public readonly struct DelegateStock : IBlueprintStock
    {
        private readonly Func<int, int> stockOf;

        public DelegateStock(Func<int, int> stockOf) => this.stockOf = stockOf;

        public int StockOf(int objectId) => stockOf != null ? stockOf(objectId) : int.MaxValue;
    }

    public struct BlueprintResult
    {
        public int Placed;
        public int Failed;
        public WorldEditResult Result;
        public PlacementResult Placement;
    }

    public static class WorldEdits
    {
        public static bool InReach(float2 self, long pos, float reach)
        {
            float2 delta = new(Position2Int.GetX(pos) - self.x, Position2Int.GetY(pos) - self.y);
            return !(math.lengthsq(delta) > reach * reach);
        }

        public static WorldEditResult TryPickUp(MapGenerator generator, ObjectInfoRegistry registry, float2 self, float reach,
            long pos, int level, bool canReceive, bool flush, out int prefabId, out int amount)
        {
            prefabId = ObjectInstInfo.PlaceholderId;
            amount = 0;
            if (!InReach(self, pos, reach)) return WorldEditResult.Refused;
            if (!canReceive) return WorldEditResult.Refused;
            return TakeOff(generator, registry, pos, level, false, flush, out prefabId, out amount);
        }

        // The end of mining: the caller has checked the tool and the time (MiningLaw).
        public static WorldEditResult TryMine(MapGenerator generator, ObjectInfoRegistry registry, float2 self, float reach,
            long pos, int level, bool canReceive, bool flush, out int prefabId, out int amount)
        {
            prefabId = ObjectInstInfo.PlaceholderId;
            amount = 0;
            if (!InReach(self, pos, reach) || !canReceive) return WorldEditResult.Refused;
            return TakeOff(generator, registry, pos, level, true, flush, out prefabId, out amount);
        }

        private static WorldEditResult TakeOff(MapGenerator generator, ObjectInfoRegistry registry, long pos, int level, bool mined, bool flush, out int prefabId, out int amount)
        {
            prefabId = ObjectInstInfo.PlaceholderId;
            amount = 0;

            if ((uint)level >= (uint)ObjectInfo.MaxLevels) return WorldEditResult.Refused;
            if (!generator.TryGetObject(pos, level, out ObjectInstInfo inst)) return WorldEditResult.NoObject;

            ObjectInfo info = registry.Get(inst.PrefabID);
            if (info == null) return WorldEditResult.NotPickable;
            if (!mined && info.CanGather)
            {
                ObjectInfo yield = info.GatherYield;
                if (yield.Id == ObjectInfoRegistry.NoneId || registry.Get(yield.Id) == null) return WorldEditResult.NotPickable;
                prefabId = yield.Id;
                amount = info.GatherAmount;
                return WorldEditResult.Ok;
            }
            if (info.InventoryItemInfo == null) return WorldEditResult.NotPickable;
            if (info.NeedsTool && !mined) return WorldEditResult.NeedsTool;
            if (HasObjectAbove(generator, pos, in inst)) return WorldEditResult.Supported;

            if (!ApplyRemove(generator, pos, inst.PrefabID, level)) return WorldEditResult.Rejected;

            prefabId = inst.PrefabID;
            amount = inst.Amount;
            Spread(generator, pos, info.OnPickUpPattern);
            if (flush) generator.ExtraUpdate();
            return WorldEditResult.Ok;
        }

        private static unsafe bool HasObjectAbove(MapGenerator generator, long pos, in ObjectInstInfo inst)
        {
            int topLevel = inst.BaseLevel + Math.Max((int)inst.Levels, 1);
            if (topLevel >= ObjectInfo.MaxLevels) return false;
            if (generator.TryGetObject(pos, topLevel, out _)) return true;

            long chunk = MapGenerator.WorldToChunk(pos);
            if (inst.PrimaryIdx >= 0 && generator.TryGetObject(MapGenerator.BuildIdxToWorld(chunk, inst.PrimaryIdx), topLevel, out _))
                return true;
            for (int i = 0; i < inst.SecondaryCount; i++)
            {
                if (generator.TryGetObject(MapGenerator.BuildIdxToWorld(chunk, inst.SecondaryIdxs[i]), topLevel, out _))
                    return true;
            }
            return false;
        }

        public static WorldEditResult TryPlace(MapGenerator generator, ObjectInfoRegistry registry, float2 self, float reach,
            long pos, int level, int objectId, int amount, int stock, bool flush, out PlacementResult placement, ushort appearanceId = 0)
        {
            placement = PlacementResult.Ok;
            WorldEditResult gate = Gate(self, reach, pos, amount, stock);
            if (gate != WorldEditResult.Ok) return gate;
            return Place(generator, registry, pos, level, objectId, amount, flush, out placement, appearanceId);
        }

        public static WorldEditResult TryRepaint(MapGenerator generator, ObjectInfoRegistry registry, float2 self, float reach,
            long pos, int level, ushort appearanceId, bool flush)
        {
            if (!InReach(self, pos, reach) || (uint)level >= ObjectInfo.MaxLevels) return WorldEditResult.Refused;
            if (!generator.TryGetObject(pos, level, out ObjectInstInfo instance)) return WorldEditResult.NoObject;

            ObjectInfo type = registry.Get(instance.PrefabID);
            ushort stored = ConstructionAppearanceCatalog.ResolveId(type, appearanceId);
            if (stored == 0 || !ConstructionAppearanceCatalog.Allows(type, appearanceId)) return WorldEditResult.InvalidAppearance;
            return generator.RepaintConstruction(pos, level, stored, flush) ? WorldEditResult.Ok : WorldEditResult.NoObject;
        }

        public static WorldEditResult CanPlace(MapGenerator generator, ObjectInfoRegistry registry, float2 self, float reach,
            long pos, int level, int objectId, int amount, int stock, out PlacementResult placement)
        {
            placement = PlacementResult.Ok;
            WorldEditResult gate = Gate(self, reach, pos, amount, stock);
            if (gate != WorldEditResult.Ok) return gate;
            return Validate(generator, registry, pos, level, objectId, out _, out placement);
        }

        private static WorldEditResult Gate(float2 self, float reach, long pos, int amount, int stock)
        {
            if (!InReach(self, pos, reach)) return WorldEditResult.Refused;
            if (amount <= 0 || stock < amount) return WorldEditResult.NotOwned;
            return WorldEditResult.Ok;
        }

        private static WorldEditResult Validate(MapGenerator generator, ObjectInfoRegistry registry, long pos, int level, int objectId,
            out ObjectInfo info, out PlacementResult placement)
        {
            placement = PlacementResult.Ok;
            info = registry.Get(objectId);
            if (info == null) return WorldEditResult.UnknownObject;
            if (info.InventoryItemInfo == null || !info.InventoryItemInfo.isPlaceable) return WorldEditResult.NotPlaceable;

            int levels = Math.Max(info.Levels, 1);
            if (level < 0 || level > ObjectInfo.MaxLevels - levels)
            {
                placement = PlacementResult.InvalidLevels;
                return WorldEditResult.Refused;
            }

            placement = generator.CanPlaceSnapped(pos, info, level);
            return placement == PlacementResult.Ok ? WorldEditResult.Ok : WorldEditResult.Rejected;
        }

        private static WorldEditResult Place(MapGenerator generator, ObjectInfoRegistry registry, long pos, int level, int objectId, int amount, bool flush, out PlacementResult placement, ushort appearanceId = 0)
        {
            WorldEditResult valid = Validate(generator, registry, pos, level, objectId, out ObjectInfo info, out placement);
            if (valid != WorldEditResult.Ok) return valid;

            placement = generator.TryPlaceSnapped(pos, info, amount, level, appearanceId);
            if (placement == PlacementResult.Ok && flush) generator.ExtraUpdate();

            return placement switch
            {
                PlacementResult.Ok => WorldEditResult.Ok,
                PlacementResult.InvalidAppearance => WorldEditResult.InvalidAppearance,
                _ => WorldEditResult.Rejected
            };
        }

        public static long BlueprintCellPos(long anchorWorldPos, Vector2Int offset) =>
            Position2Int.Pack(
                Position2Int.GetX(anchorWorldPos) + offset.x * MapGenerator.BuildScale,
                Position2Int.GetY(anchorWorldPos) + offset.y * MapGenerator.BuildScale);

        public static BlueprintResult TryPlaceBlueprint(MapGenerator generator, ObjectInfoRegistry registry, IBlueprintSource blueprint,
            float2 self, float reach, long anchorWorldPos, Func<int, int> stockOf) =>
            TryPlaceBlueprint(generator, registry, blueprint, self, reach, anchorWorldPos, new DelegateStock(stockOf));

        public static BlueprintResult TryPlaceBlueprint<TStock>(MapGenerator generator, ObjectInfoRegistry registry, IBlueprintSource blueprint,
            float2 self, float reach, long anchorWorldPos, TStock stockSource) where TStock : struct, IBlueprintStock
        {
            var report = new BlueprintResult { Failed = -1, Result = WorldEditResult.Refused, Placement = PlacementResult.Ok };
            if (blueprint == null || (blueprint is UnityEngine.Object destroyed && destroyed == null)
                || BlueprintRules.Check(blueprint, registry) != BlueprintReject.None) return report;

            int count = blueprint.CellCount;
            Span<int> ids = stackalloc int[BlueprintInfo.CellCap];
            Span<int> used = stackalloc int[BlueprintInfo.CellCap];
            int kinds = 0;

            for (int i = 0; i < count; i++)
            {
                ref readonly BlueprintCell cell = ref blueprint.CellAt(i);
                int slot = ids[..kinds].IndexOf((int)cell.ObjectId);
                if (slot < 0)
                {
                    slot = kinds++;
                    ids[slot] = cell.ObjectId;
                    used[slot] = 0;
                }

                int stock = stockSource.StockOf(cell.ObjectId);
                WorldEditResult check = CanPlace(generator, registry, self, reach, BlueprintCellPos(anchorWorldPos, cell.Offset),
                    cell.Level, cell.ObjectId, 1, stock - used[slot], out PlacementResult placement);
                if (check != WorldEditResult.Ok)
                {
                    report.Failed = i;
                    report.Result = check;
                    report.Placement = placement;
                    return report;
                }

                used[slot]++;
            }

            for (int i = 0; i < count; i++)
            {
                ref readonly BlueprintCell cell = ref blueprint.CellAt(i);
                WorldEditResult applied = Place(generator, registry, BlueprintCellPos(anchorWorldPos, cell.Offset),
                    cell.Level, cell.ObjectId, 1, false, out PlacementResult placement);
                if (applied != WorldEditResult.Ok)
                {
                    report.Failed = i;
                    report.Result = applied;
                    report.Placement = placement;
                    break;
                }

                report.Placed++;
            }

            if (report.Placed > 0) generator.ExtraUpdate();
            if (report.Failed < 0) report.Result = WorldEditResult.Ok;
            return report;
        }

        // One cell of a plan through the same checks and placement as the whole plan; the stock is what the placer holds of the cell's object.
        public static WorldEditResult TryPlaceBlueprintCell(MapGenerator generator, ObjectInfoRegistry registry, IBlueprintSource blueprint, int index,
            float2 self, float reach, long anchorWorldPos, int stock, bool flush, out PlacementResult placement)
        {
            placement = PlacementResult.Ok;
            if (blueprint == null || (uint)index >= (uint)blueprint.CellCount) return WorldEditResult.Refused;
            ref readonly BlueprintCell cell = ref blueprint.CellAt(index);
            return TryPlace(generator, registry, self, reach, BlueprintCellPos(anchorWorldPos, cell.Offset),
                cell.Level, cell.ObjectId, 1, stock, flush, out placement);
        }

        // Takes an object out of the world without a receiver: wear and decay, not a pick-up.
        public static bool Remove(MapGenerator generator, long pos, int level, int prefabId, bool flush)
        {
            bool removed = ApplyRemove(generator, pos, prefabId, level);
            if (removed && flush) generator.ExtraUpdate();
            return removed;
        }

        public static void MirrorPickUp(MapGenerator generator, long pos, int prefabId) =>
            MirrorPickUp(generator, pos, 0, prefabId);

        public static void MirrorPickUp(MapGenerator generator, long pos, int level, int prefabId)
        {
            ApplyRemove(generator, pos, prefabId, level);
            generator.ExtraUpdate();
        }

        public static void MirrorPlace(MapGenerator generator, ObjectSystem objects, long pos, int objectId) =>
            MirrorPlace(generator, objects, pos, 0, objectId);

        public static void MirrorPlace(MapGenerator generator, ObjectSystem objects, long pos, int level, int objectId)
        {
            ObjectInfo info = objects.GetInfo(objectId);
            if (info == null) return;
            generator.TryPlaceSnapped(pos, info, 1, level);
            generator.ExtraUpdate();
        }

        private static bool ApplyRemove(MapGenerator generator, long pos, int prefabId, int level)
        {
            var remove = new WorldCommand
            {
                Kind = WorldCommand.Remove,
                Pos = pos,
                PrefabId = prefabId,
                ExpectedPrefabId = prefabId,
                BaseLevel = (byte)level
            };
            return generator.ApplyImmediate(in remove);
        }

        public static void MirrorCommand(MapGenerator generator, in WorldCommand command)
        {
            generator.ApplyImmediate(in command);
            generator.ExtraUpdate();
        }

        private static bool ApplyAdd(MapGenerator generator, long pos, ObjectInfo info, int amount, int baseLevel)
        {
            var add = new WorldCommand
            {
                Kind = WorldCommand.Add,
                Pos = pos,
                PrefabId = info.Id,
                Amount = amount,
                ExpectedPrefabId = WorldCommand.NoExpectation,
                Levels = (byte)Math.Max(info.Levels, 1),
                BaseLevel = (byte)baseLevel
            };
            return generator.ApplyImmediate(in add);
        }

        private static void Spread(MapGenerator generator, long pos, SpreadPattern pattern)
        {
            if (pattern == null) return;

            if (pattern.main != null) ApplyAdd(generator, pos, pattern.main, pattern.main.DefaultAmount, 0);
            if (pattern.other == null) return;

            Vector2Int center = Position2Int.UnpackToVector(pos);
            for (int i = 0; i < pattern.other.Length; i++)
            {
                ObjectInfo other = pattern.other[i];
                if (other == null) continue;
                long point = Position2Int.Pack(Extension.GetRandomPointAround(center, pattern.factor));
                ApplyAdd(generator, point, other, other.DefaultAmount, 0);
            }
        }
    }
}
