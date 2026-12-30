using System;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.Extensions;

namespace TheRavine.Generator
{
    public partial class MapGenerator
    {
        public bool TryAddObject(
            long worldPos,
            Vector3 realPos,
            int prefabID,
            int amount,
            ReadOnlySpan<Vector2Int> additionalWorldCells = default,
            int levels = 1,
            int baseLevel = 0) =>
            TryAddObjectEx(worldPos, realPos, prefabID, amount, additionalWorldCells, levels, baseLevel) == PlacementResult.Ok;

        bool IWorldCommandTarget.TryAddObject(
            long worldPos,
            Vector3 realPos,
            int prefabID,
            int amount,
            ReadOnlySpan<Vector2Int> additionalWorldCells,
            int levels) =>
            ((IWorldCommandTarget)this).TryAddObject(worldPos, realPos, prefabID, amount, additionalWorldCells, levels, 0);

        bool IWorldCommandTarget.TryAddObject(
            long worldPos,
            Vector3 realPos,
            int prefabID,
            int amount,
            ReadOnlySpan<Vector2Int> additionalWorldCells,
            int levels,
            int baseLevel)
        {
            ObjectInfo info = additionalWorldCells.IsEmpty && objectSystem != null ? objectSystem.GetInfo(prefabID) : null;
            return info != null
                ? TryAddFromInfo(worldPos, realPos, info, amount, levels, baseLevel) == PlacementResult.Ok
                : TryAddObjectEx(worldPos, realPos, prefabID, amount, additionalWorldCells, levels, baseLevel) == PlacementResult.Ok;
        }

        public PlacementResult TryAddFromInfo(long worldPos, Vector3 realPos, ObjectInfo info, int amount, int levels, int baseLevel = 0)
        {
            worldPos = Footprint.Anchor(info, worldPos);
            Span<Vector2Int> cells = stackalloc Vector2Int[ObjectInstInfo.MaxSecondary];
            int count = Footprint.Resolve(info, Position2Int.UnpackToVector(worldPos), cells);
            if (count > cells.Length)
            {
                RavineLog.Warning($"[MapGenerator] Too many secondary cells: {count} > {ObjectInstInfo.MaxSecondary}");
                return PlacementResult.TooManyCells;
            }

            return TryAddObjectEx(worldPos, realPos, info.Id, amount, cells[..count], levels, baseLevel);
        }

        public float PlacementY(long worldPos, ObjectInfo info, int baseLevel)
        {
            worldPos = Footprint.Anchor(info, worldPos);
            float top = GetRealPosition(worldPos).y;
            if (info != null)
            {
                Span<Vector2Int> cells = stackalloc Vector2Int[ObjectInstInfo.MaxSecondary];
                int count = Footprint.Resolve(info, Position2Int.UnpackToVector(worldPos), cells);
                if (count > cells.Length) count = 0;
                long last = Footprint.TerrainAnchor(worldPos);
                for (int i = 0; i < count; i++)
                {
                    long cell = Position2Int.Pack(cells[i]);
                    long terrain = Footprint.TerrainAnchor(cell);
                    if (terrain == last) continue;
                    last = terrain;
                    top = math.max(top, GetRealPosition(cell).y);
                }
            }

            return LevelSpace.SnapY(top, baseLevel, Settings.levelHeight);
        }

        public PlacementResult TryPlaceSnapped(long worldPos, ObjectInfo info, int amount, int baseLevel, ushort appearanceId = 0)
        {
            if (!ConstructionAppearanceCatalog.Allows(info, appearanceId)) return PlacementResult.InvalidAppearance;
            worldPos = Footprint.Anchor(info, worldPos);
            Span<Vector2Int> cells = stackalloc Vector2Int[ObjectInstInfo.MaxSecondary];
            int count = Footprint.Resolve(info, Position2Int.UnpackToVector(worldPos), cells);
            if (count > cells.Length)
            {
                RavineLog.Warning($"[MapGenerator] Too many secondary cells: {count} > {ObjectInstInfo.MaxSecondary}");
                return PlacementResult.TooManyCells;
            }

            float y = PlacementY(worldPos, info, baseLevel);
            Vector3 realPos = GetRealPosition(worldPos);
            realPos.y = y;

            ushort stored = ConstructionAppearanceCatalog.ResolveId(info, appearanceId);
            PlacementResult result = TryAddObjectEx(worldPos, realPos, info.Id, amount, cells[..count], info.Levels, baseLevel, stored);
            if (result != PlacementResult.Ok) return result;

            FillGround(worldPos, y);
            for (int i = 0; i < count; i++)
                FillGround(Position2Int.Pack(cells[i]), y);
            return PlacementResult.Ok;
        }

        private void FillGround(long worldPos, float objectY)
        {
            long chunk = WorldToChunk(worldPos);
            if (!mapData.TryGetValue(chunk, out ChunkData cd)) return;

            int idx = WorldToLocalIdxTerrain(worldPos);
            if (!LevelSpace.NeedsFill(objectY, cd.HeightRaw[idx], Settings.levelHeight)) return;

            SetTerrainHeight(chunk, cd, idx, objectY);
        }

        public PlacementResult TryAddObjectEx(
            long worldPos,
            Vector3 realPos,
            int prefabID,
            int amount,
            ReadOnlySpan<Vector2Int> additionalWorldCells = default,
            int levels = 1,
            int baseLevel = 0,
            ushort appearanceId = 0)
        {
            Span<int> additionalLocalIdxs = stackalloc int[ObjectInstInfo.MaxSecondary];
            PlacementResult check = CheckAdd(worldPos, additionalWorldCells, levels, baseLevel, additionalLocalIdxs,
                out ChunkData cd, out int primaryIdx, out int unique);
            if (check != PlacementResult.Ok) return check;

            var info = new ObjectInstInfo(realPos, prefabID, amount) { AppearanceId = appearanceId };
            if (!cd.TryAddObject(primaryIdx, in info, additionalLocalIdxs[..unique], levels, baseLevel, out PlacementResult result))
                return result;

            MarkChunkDirty(WorldToChunk(worldPos));
            TouchEdited(worldPos, additionalWorldCells);
            return PlacementResult.Ok;
        }

        internal bool RepaintConstruction(long worldPos, int level, ushort appearance, bool flush)
        {
            long key = WorldToChunk(worldPos);
            if (!mapData.TryGetValue(key, out ChunkData chunk)
                || !chunk.TrySetAppearance(WorldToLocalIdxBuild(worldPos), level, appearance, out bool changed)) return false;
            if (changed)
            {
                MarkChunkDirty(key);
                if (flush) ExtraUpdate();
            }
            return true;
        }

        public PlacementResult CanPlaceSnapped(long worldPos, ObjectInfo info, int baseLevel)
        {
            worldPos = Footprint.Anchor(info, worldPos);
            Span<Vector2Int> cells = stackalloc Vector2Int[ObjectInstInfo.MaxSecondary];
            int count = Footprint.Resolve(info, Position2Int.UnpackToVector(worldPos), cells);
            if (count > cells.Length) return PlacementResult.TooManyCells;

            Span<int> additionalLocalIdxs = stackalloc int[ObjectInstInfo.MaxSecondary];
            return CheckAdd(worldPos, cells[..count], info.Levels, baseLevel, additionalLocalIdxs, out _, out _, out _);
        }

        private PlacementResult CheckAdd(
            long worldPos,
            ReadOnlySpan<Vector2Int> additionalWorldCells,
            int levels,
            int baseLevel,
            Span<int> additionalLocalIdxs,
            out ChunkData cd,
            out int primaryIdx,
            out int unique)
        {
            unique = 0;
            primaryIdx = 0;
            long chunk = WorldToChunk(worldPos);
            cd = ChunkForCell(chunk);
            if (cd == null) return PlacementResult.NoChunk;

            primaryIdx = WorldToLocalIdxBuild(worldPos);

            int secCount = additionalWorldCells.Length;
            if (secCount > ObjectInstInfo.MaxSecondary)
            {
                RavineLog.Warning($"[MapGenerator] Too many secondary cells: {secCount} > {ObjectInstInfo.MaxSecondary}");
                return PlacementResult.TooManyCells;
            }

            for (int i = 0; i < secCount; i++)
            {
                long worldCell = Position2Int.Pack(additionalWorldCells[i]);

                if (WorldToChunk(worldCell) != chunk)
                {
                    RavineLog.Warning(
                        $"[MapGenerator] AdditionalCell {additionalWorldCells[i]} falls outside " +
                        $"primary chunk {chunk}. Cross-chunk multi-cell objects are not supported.");
                    return PlacementResult.CrossChunk;
                }

                int local = WorldToLocalIdxBuild(worldCell);
                if (local == primaryIdx || additionalLocalIdxs[..unique].IndexOf(local) >= 0) continue;
                additionalLocalIdxs[unique++] = local;
            }

            return cd.CanAdd(primaryIdx, additionalLocalIdxs[..unique], levels, baseLevel);
        }

        private void TouchEdited(long worldPos, ReadOnlySpan<Vector2Int> additionalWorldCells)
        {
            WorldCommandBuffer commands = Commands;
            if (commands == null || !commands.HasAnyPendingRemove) return;

            commands.Touch(worldPos);
            for (int i = 0; i < additionalWorldCells.Length; i++)
                commands.Touch(Position2Int.Pack(additionalWorldCells[i]));
        }

        public bool TryGetObject(long worldPos, out ObjectInstInfo info)
        {
            if (!mapData.TryGetValue(WorldToChunk(worldPos), out ChunkData cd))
            {
                info = default;
                return false;
            }

            return cd.TryGetObject(WorldToLocalIdxBuild(worldPos), out info);
        }

        public bool TryGetObject(long worldPos, int level, out ObjectInstInfo info)
        {
            if (!mapData.TryGetValue(WorldToChunk(worldPos), out ChunkData cd))
            {
                info = default;
                return false;
            }

            return cd.TryGetObject(WorldToLocalIdxBuild(worldPos), level, out info);
        }

        public bool RemoveObject(long worldPos) => RemoveObject(worldPos, 0);

        public bool RemoveObject(long worldPos, int level)
        {
            long chunk = WorldToChunk(worldPos);
            if (!mapData.TryGetValue(chunk, out ChunkData cd))
                return false;

            int idx = WorldToLocalIdxBuild(worldPos);
            bool track = Commands != null && Commands.HasAnyPendingRemove;
            ObjectInstInfo removed = default;
            if (track) cd.TryGetObject(idx, level, out removed);

            if (!cd.RemoveObject(idx, level))
                return false;

            MarkChunkDirty(chunk);
            TouchEdited(worldPos, default);
            if (track) TouchObjectCells(chunk, in removed);
            return true;
        }

        private unsafe void TouchObjectCells(long chunk, in ObjectInstInfo obj)
        {
            WorldCommandBuffer commands = Commands;
            commands.Touch(BuildIdxToWorld(chunk, obj.PrimaryIdx));
            for (int i = 0; i < obj.SecondaryCount; i++)
                commands.Touch(BuildIdxToWorld(chunk, obj.SecondaryIdxs[i]));
        }

        public bool ContainsObject(long worldPos)
        {
            if (!mapData.TryGetValue(WorldToChunk(worldPos), out ChunkData cd))
                return false;

            return cd.Occupancy[WorldToLocalIdxBuild(worldPos)] != 0;
        }

        public bool ContainsObjectInTerrainCell(long worldPos)
        {
            if (!mapData.TryGetValue(WorldToChunk(worldPos), out ChunkData cd))
                return false;

            return cd.TerrainCellOccupied(WorldToLocalIdxTerrain(worldPos));
        }

        public bool HasRoofAt(long worldPos) =>
            mapData.TryGetValue(WorldToChunk(worldPos), out ChunkData cd) && cd.HasRoofAt(WorldToLocalIdxBuild(worldPos));

        public bool IsOccupiedAt(long worldPos, int level)
        {
            if (!mapData.TryGetValue(WorldToChunk(worldPos), out ChunkData cd))
                return false;

            return cd.HasLevelAt(WorldToLocalIdxBuild(worldPos), level);
        }

        public bool TryToAddPositionToChunk(long worldPos)
        {
            if (ContainsObject(worldPos))
                return false;

            long chunk = WorldToChunk(worldPos);
            ChunkData cd = GetMapData(chunk);

            var placeholder = new ObjectInstInfo(
                GetRealPosition(worldPos), ObjectInstInfo.PlaceholderId, 0);

            if (!cd.TryAddObject(WorldToLocalIdxBuild(worldPos), in placeholder))
                return false;

            MarkChunkDirty(chunk);
            TouchEdited(worldPos, default);
            return true;
        }

        public void MarkChunkDirty(long chunkKey)
        {
            if (!mapData.TryGetValue(chunkKey, out ChunkData chunk) || chunk.DirtyQueued) return;
            chunk.DirtyQueued = true;
            chunk.DirtyKey = chunkKey;
            chunk.DirtyPrevious = dirtyTail;
            chunk.DirtyNext = null;
            if (dirtyTail != null) dirtyTail.DirtyNext = chunk;
            else dirtyHead = chunk;
            dirtyTail = chunk;
        }

        private void UnqueueDirty(ChunkData chunk)
        {
            if (!chunk.DirtyQueued) return;
            if (chunk.DirtyPrevious != null) chunk.DirtyPrevious.DirtyNext = chunk.DirtyNext;
            else dirtyHead = chunk.DirtyNext;
            if (chunk.DirtyNext != null) chunk.DirtyNext.DirtyPrevious = chunk.DirtyPrevious;
            else dirtyTail = chunk.DirtyPrevious;
            chunk.DirtyPrevious = chunk.DirtyNext = null;
            chunk.DirtyQueued = false;
        }
    }
}
