using Unity.Mathematics;
using Unity.Netcode;
using UnityEngine;

using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;

namespace TheRavine.EntityControl
{
    // The client says which block it looks at with which tool; the time, the tool and the taking are the server's.
    public partial class PlayerController
    {
        [SerializeField, Min(0.1f)] private float mineRetrySeconds = 0.5f;
        private bool mineAimed, mineAsked;
        private Vector3 mineAt;
        private long mineCell;
        private double mineNextAsk;
        private MiningWork mineWork;

        // How far a thing may be to be taken off the ground.
        private float PickReach => math.max(aimComponent.PickDistance * math.SQRT2, aimComponent.CrosshairDistance);

        public float HandReach => aimComponent != null ? PickReach : 0f;

        // With a tool in hand the look first seeks a block to mine, and only then a place to put the tool down.
        private bool TryLookAtMineable(in AimStand stand, out ObjectInstInfo target)
        {
            target = default;
            if (!TryGetMiner(out _) ||
                !TryLookAt(in stand, false, ObjectInfo.MaxLevels - 1, AimSnap.NoCell, out long cell, out int level) ||
                !IsMineable(cell, level, out target)) return false;
            aimCell = cell;
            aimLevel = level;
            return true;
        }

        private static bool TryGetMiner(out int toolId)
        {
            toolId = ServiceLocator.Services.TryGet(out IPlacementSource placement) ? placement.ActiveMinerObjectId : -1;
            return toolId >= 0;
        }

        private bool IsMineable(long cell, int level, out ObjectInstInfo target)
        {
            target = default;
            return aimObjects != null && cell != AimSnap.NoCell && TryGetMiner(out int toolId) && map.TryGetObject(cell, level, out target)
                && MiningLaw.CanMine(aimObjects.GetInfo(target.PrefabID), aimObjects.GetInfo(toolId));
        }

        private void AimMining(bool aimed, in ObjectInstInfo target)
        {
            if (!aimed || (mineAimed && target.Position != mineAt)) StopMining();
            if (!aimed) return;

            mineAimed = true;
            mineAt = target.Position;
            double now = Time.unscaledTimeAsDouble;
            if (mineAsked || now < mineNextAsk || !TryGetMiner(out int toolId)) return;
            mineNextAsk = now + mineRetrySeconds;
            if (!ServiceLocator.Services.TryGet(out IPlacementSource placement) || !placement.HasRoomFor(target.PrefabID, target.Amount)) return;

            mineAsked = true;
            mineCell = aimCell;
            MineRequestServerRpc(aimCell, (byte)aimLevel, toolId);
        }

        private void StopMining()
        {
            if (!mineAimed) return;
            mineAimed = false;
            if (!mineAsked) return;
            mineAsked = false;
            entityEventBus?.Invoke(playerEntity, new MineEvent { Position = mineCell });
            if (IsSpawned && NetworkManager != null && NetworkManager.IsListening && !NetworkManager.ShutdownInProgress) MineStopServerRpc();
        }

        [ServerRpc]
        private void MineRequestServerRpc(long cell, byte level, int toolId)
        {
            mineWork = default;
            float seconds = 0f;
            if (aimComponent != null && level < ObjectInfo.MaxLevels && (uint)toolId <= ushort.MaxValue &&
                TryResolveEditor(cell, PickReach, out MapGenerator generator, out ObjectSystem objects, out _))
            {
                ObjectInfo tool = objects.GetInfo(toolId);
                if (generator.TryGetObject(cell, level, out ObjectInstInfo target) && MiningLaw.CanMine(objects.GetInfo(target.PrefabID), tool) &&
                    HasTool(tool) && CanReceive(generator, objects, cell, level, mined: true))
                {
                    float rule = SimulationRules.Active.MineSeconds / (skillGraph != null ? skillGraph.Modifiers.MineSpeed : 1f);
                    mineWork = MiningWork.Begin(cell, level, in target, tool, SimulationClock.TimeD, rule);
                    seconds = MiningLaw.Seconds(tool, rule);
                }
                else Refuse(cell, EditRefusal.Mine);
            }
            MineStateClientRpc(cell, level, seconds, OwnerTarget());
        }

        [ServerRpc]
        private void MineStopServerRpc() => mineWork = default;

        private bool HasTool(ObjectInfo tool) => !UsesLedger || ledger.Count(tool.InventoryItemInfo) > 0;

        private void TickMining()
        {
            if (!mineWork.Active) return;

            MiningWork work = mineWork;
            Vector3 self = transform.position;
            var at = new float2(self.x, self.z);
            float reach = PickReach + reachTolerance + LatencyCompensation();
            if (!ServiceLocator.Services.TryGet(out MapGenerator generator) || !ServiceLocator.Services.TryGet(out ObjectSystem objects) ||
                !TryGetMortality(out MortalityComponent mortality) || mortality.IsDead || !HasTool(work.Tool) ||
                !WorldEdits.InReach(at, work.Cell, reach) ||
                !generator.TryGetObject(work.Cell, work.Level, out ObjectInstInfo target) || !work.IsOn(in target))
            {
                mineWork = default;
                MineStateClientRpc(work.Cell, work.Level, 0f, OwnerTarget());
                return;
            }
            if (!work.Done(SimulationClock.TimeD)) return;

            mineWork = default;
            WorldEditResult result = WorldEdits.TryMine(generator, objects.infoRegistry, at, reach, work.Cell, work.Level,
                CanReceive(generator, objects, work.Cell, work.Level, mined: true), true, out int prefabId, out int amount);
            bool ok = result == WorldEditResult.Ok;
            if (ok)
            {
                Receive(objects, work.Cell, work.Level, prefabId, amount, false);
                WearTool(work.Tool);
                skillGraph?.Train(SkillEvent.Mine);
                skillGraph?.Train(SkillEvent.Tool);
            }
            else Refuse(work.Cell, EditRefusal.Mine, result);
            MineStateClientRpc(work.Cell, work.Level, 0f, OwnerTarget());
            PickUpResultClientRpc(work.Cell, work.Level, prefabId, amount, ok, OwnerTarget());
        }

        // Seconds above zero: the work began. Zero: it is over, with or without the block.
        [ClientRpc]
        private void MineStateClientRpc(long cell, byte level, float seconds, ClientRpcParams rpcParams = default)
        {
            if (!mineAsked || cell != mineCell || !math.isfinite(seconds)) return;
            if (seconds <= 0f)
            {
                mineAsked = false;
                mineNextAsk = Time.unscaledTimeAsDouble + mineRetrySeconds;
            }
            entityEventBus?.Invoke(playerEntity, new MineEvent { Position = cell, Level = level, Seconds = seconds });
        }
    }
}
