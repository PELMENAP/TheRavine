using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

using TheRavine.EntityControl;
using TheRavine.Generator;
using TheRavine.ObjectControl;

public partial class EntityManager
{
    private EconomyWorld _economyWorld;

    // What the deals of the economy read of the living world. Built only when a deal asks, so a world without deals pays nothing.
    private sealed class EconomyWorld : ILessonWorld, INewsWorld, ICaravanWorld, IPeddlerWorld
    {
        private readonly EntityManager _manager;
        private readonly Dictionary<int, EntityModel> _byId = new();
        private readonly EntityModel[] _found = new EntityModel[32];
        private bool _stale = true;
        private long[] _chunks = new long[64];
        private ObjectInfoRegistry _objects;

        public EconomyWorld(EntityManager manager) => _manager = manager;

        // Creatures were born or died since the ids were last read.
        public void Invalidate() => _stale = true;

        public int SkillCount => SkillAtlas.Active.Count;

        public bool TryPosition(int account, out float2 position)
        {
            position = default;
            if (CodexAuthor.IsPlayer(account))
            {
                if (!TryBody(account, out _, out PlayerBody body)) return false;
                Vector3 at = body.Position;
                position = new float2(at.x, at.z);
                return true;
            }
            if (!TryCreature(account, out EntityModel model)) return false;
            position = model.Position2D;
            return true;
        }

        public float Level(int account, int skill)
        {
            if (CodexAuthor.IsPlayer(account))
                return TryBody(account, out PlayerEntity player, out _) ? player.GetEntityComponent<PlayerSkillGraph>()?.Level(skill) ?? 0f : 0f;
            return TryCreature(account, out EntityModel model) ? model.SkillLevel(skill) : 0f;
        }

        public bool CanLearn(int account, int skill)
        {
            if (CodexAuthor.IsPlayer(account))
                return TryBody(account, out PlayerEntity player, out _) &&
                    (player.GetEntityComponent<PlayerSkillGraph>()?.CanLearn(skill) ?? false);
            return TryCreature(account, out EntityModel model) && model.CanLearnSkill(skill);
        }

        public int Nearby(float2 position, float radius, int[] accounts)
        {
            int found = _manager._grid.FindInRadius(new Vector3(position.x, 0f, position.y), null, radius, _found);
            int n = 0;
            for (int i = 0; i < found; i++)
            {
                var model = _found[i];
                _found[i] = null;
                if (n == accounts.Length || model == null || model.IsDisposed || model.IsDeathPending || model.IsWild) continue;
                accounts[n++] = model.EntityId;
            }
            return n;
        }

        // Food is what a creature could find there; danger is a predator about or a fire that burns there.
        public bool Holds(NewsKind kind, float2 position)
        {
            float radius = SimulationRules.Active.NewsCheckRadius;
            if (kind == NewsKind.Food)
            {
                var index = _manager.FoodIndex;
                return index != null && index.TryFindNearestFood(position.x, position.y, radius, out _, out _, 0);
            }

            int found = _manager._grid.FindInRadius(new Vector3(position.x, 0f, position.y), null, radius, _found);
            bool predator = false;
            for (int i = 0; i < found; i++)
            {
                var model = _found[i];
                _found[i] = null;
                predator |= model != null && !model.IsDisposed && !model.IsDeathPending && model.IsWild;
            }
            var fire = _manager._map != null ? _manager._map.Events?.Fire : null;
            return predator || (fire != null && fire.BurningCount > 0 && fire.HeatDamageAt(position) > 0f);
        }

        public bool Visited(int buyer, float2 position, float radius)
        {
            float radius2 = radius * radius;
            if (CodexAuthor.IsColony(buyer))
            {
                if (!_manager._colonies.TryGetById(CodexAuthor.ColonyOf(buyer), out ColonyState colony)) return false;
                var members = colony.Members;
                for (int i = 0; i < members.Length; i++)
                    if (math.distancesq(_manager._entities[members[i]].Position2D, position) <= radius2) return true;
                return false;
            }
            return TryPosition(buyer, out float2 at) && math.distancesq(at, position) <= radius2;
        }

        public float Speed(float2 from, float2 to)
        {
            var map = _manager._map;
            if (map == null || !map.TrySampleHeightBilinear(to.x, to.y, out _)) return 1f;
            if (RavineProfile.IsWall(map.Ravine.Blend(to.y)) || map.TryGetWaterSurface(to.x, to.y, out _)) return 0f;
            float2 direction = to - from;
            return math.lengthsq(direction) > 1e-6f ? map.GetSpeedModifier(to.x, to.y, direction) : 1f;
        }

        private const int GoodsLooks = 8;

        public bool TryFindGoods(float away, out long place, out float2 centre, out int goods)
        {
            place = 0L;
            centre = default;
            goods = 0;
            var map = _manager._map;
            if (map == null) return false;
            int count = map.CopyLoadedChunkKeys(ref _chunks);
            for (int look = 0; look < GoodsLooks && count > 0; look++)
            {
                long key = _chunks[RavineRandom.RangeInt(count)];
                float2 at = ChunkFoodIndex.ChunkCenter(key);
                bool near = !(Speed(at, at) > 0f);
                for (int c = 0; c < _manager._colonies.Count && !near; c++)
                {
                    var nest = _manager._colonies[c].Nest;
                    near = nest != null && math.distance(nest.Position, at) < away;
                }
                if (near || !map.TryGetChunk(key, out ChunkData chunk) || !chunk.Objects.IsCreated) continue;

                int found = 0;
                for (int i = 0; i < chunk.Objects.Length; i++)
                    if (UnitsOf(chunk.Objects[i], out _) > 0f) found++;
                if (found <= goods) continue;
                goods = found;
                place = key;
                centre = at;
            }
            return goods > 0;
        }

        public bool TryNearestGood(long place, float2 at, int keep, out long cell, out float2 position)
        {
            cell = 0L;
            position = default;
            var map = _manager._map;
            if (map == null || !map.TryGetChunk(place, out ChunkData chunk) || !chunk.Objects.IsCreated) return false;
            int found = 0;
            float best = float.MaxValue;
            for (int i = 0; i < chunk.Objects.Length; i++)
            {
                ObjectInstInfo item = chunk.Objects[i];
                if (!(UnitsOf(in item, out _) > 0f)) continue;
                found++;
                float2 there = new(item.Position.x, item.Position.z);
                float d2 = math.distancesq(there, at);
                if (d2 >= best) continue;
                best = d2;
                position = there;
                cell = TheRavine.Extensions.Position2Int.Pack((int)math.floor(there.x), (int)math.floor(there.y));
            }
            return found > keep;
        }

        public float Take(float2 at, long cell, out int good)
        {
            good = ObjectInstInfo.PlaceholderId;
            var map = _manager._map;
            if (map == null || !map.TryGetObject(cell, 0, out ObjectInstInfo item)) return 0f;
            float units = UnitsOf(in item, out good);
            // The cell is named by its corner, the thing may lie at the far side of it.
            float reach = SimulationRules.Active.PeddlerReach + 1.5f;
            return units > 0f && WorldEdits.TryPickUp(map, _objects, at, reach, cell, 0, true, false, out _, out _) == WorldEditResult.Ok ? units : 0f;
        }

        // A loose good as it lies, a loose rock as the blocks a nest would make of it. Blocks that stand are somebody's walls.
        private float UnitsOf(in ObjectInstInfo item, out int good)
        {
            good = item.PrefabID;
            var rules = SimulationRules.Active;
            if (_objects == null)
            {
                if (!ServiceLocator.Services.TryGet(out ObjectSystem objects)) return 0f;
                _objects = objects.infoRegistry;
            }
            if (rules.IsBuildingMaterial(good) || item.Amount <= 0) return 0f;
            ObjectInfo info = _objects.Get(good);
            if (info == null) return 0f;
            if (info.StoneSize > 0f)
            {
                good = rules.StoneBlockId;
                return ObjectSensor.IsPortable(info, in item) && rules.EconomyGoodIndex(good) >= 0 ? rules.StoneBlocks(info.StoneSize) * item.Amount : 0f;
            }
            return good != rules.StoneBlockId && rules.EconomyGoodIndex(good) >= 0 ? item.Amount : 0f;
        }

        // Guards: creatures of any civil colony and players with a live body.
        public int Bodies(float2 position, float radius, int[] accounts)
        {
            int n = 0;
            float radius2 = radius * radius;
            var players = ServiceLocator.Players.GetAllPlayers();
            for (int i = 0; i < players.Count && n < accounts.Length; i++)
            {
                if (players[i] is not PlayerEntity player || player.IsDisposed) continue;
                PlayerBody body = player.Body;
                if (body == null || !body.HasVitals || body.IsDead) continue;
                Vector3 at = body.Position;
                if (math.distancesq(new float2(at.x, at.z), position) <= radius2) accounts[n++] = CodexAuthor.ForPlayer(player.ClientId);
            }

            int found = _manager._grid.FindInRadius(new Vector3(position.x, 0f, position.y), null, radius, _found);
            for (int i = 0; i < found; i++)
            {
                var model = _found[i];
                _found[i] = null;
                if (n == accounts.Length || model == null || model.IsDisposed || model.IsDeathPending || model.IsWild) continue;
                accounts[n++] = model.EntityId;
            }
            return n;
        }

        public int Recruit(float2 position, float radius, int count, int[] excluded, int excludedCount)
        {
            double until = SimulationClock.TimeD + SimulationRules.Frame.RecruitWindow;
            int found = _manager._grid.FindInRadius(new Vector3(position.x, 0f, position.y), null, radius, _found);
            int n = 0;
            for (int i = 0; i < found; i++)
            {
                var model = _found[i];
                _found[i] = null;
                if (n >= count || model == null || model.IsDisposed || model.IsDeathPending || model.IsWild) continue;
                if (model.IsRecruited || model.IsCommandRunning || !CanWalkWith(model)) continue;
                if (System.Array.IndexOf(excluded, model.EntityId, 0, excludedCount) >= 0) continue;
                model.Recruit(position, until);
                n++;
            }
            return n;
        }

        public void Follow(int account, float2 position)
        {
            if (CodexAuthor.IsPlayer(account) || !TryCreature(account, out EntityModel model)) return;
            if (CanWalkWith(model) && (model.IsRecruited || !model.IsCommandRunning))
                model.Recruit(position, SimulationClock.TimeD + SimulationRules.Frame.RecruitWindow);
        }

        private static bool CanWalkWith(EntityModel model) => !model.IsJuvenile && !model.IsHungry && !model.Plan.IsActive;

        public bool TryCreature(int id, out EntityModel model)
        {
            if (_stale)
            {
                _stale = false;
                _byId.Clear();
                for (int i = 0; i < _manager._entities.Count; i++) _byId[_manager._entities[i].EntityId] = _manager._entities[i];
            }
            return _byId.TryGetValue(id, out model) && !model.IsDisposed && !model.IsDeathPending;
        }

        private static bool TryBody(int account, out PlayerEntity player, out PlayerBody body)
        {
            player = null;
            body = null;
            if (!ServiceLocator.Players.TryGetPlayerById(CodexAuthor.ClientOf(account), out AEntity entity)) return false;
            player = entity as PlayerEntity;
            if (player == null || player.IsDisposed) return false;
            body = player.Body;
            return body != null && body.HasVitals && !body.IsDead;
        }
    }
}
