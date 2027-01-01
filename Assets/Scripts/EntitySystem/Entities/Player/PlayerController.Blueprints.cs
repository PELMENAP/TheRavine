using System;
using UnityEngine;
using Unity.Mathematics;
using Unity.Netcode;

using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;

namespace TheRavine.EntityControl
{
    public partial class PlayerController
    {
        [SerializeField] private int defaultBlueprintId;

        public bool RequestBlueprint(long anchorCell, int id)
        {
            if (!IsSpawned || !IsOwner) return false;
            if (!ServiceLocator.Services.TryGet(out ObjectSystem objects)) return false;
            BlueprintInfo blueprint = objects.infoRegistry.GetBlueprint(id);
            if (blueprint == null) return false;

            Span<int> ids = stackalloc int[BlueprintInfo.CellCap];
            Span<int> counts = stackalloc int[BlueprintInfo.CellCap];
            int kinds = blueprint.Tally(blueprint.CellCount, ids, counts);
            if (!ReserveStock(ids[..kinds], counts[..kinds])) return false;

            PlaceBlueprintRequestServerRpc(anchorCell, id);
            return true;
        }

        private void QueueBlueprint()
        {
            if (humanMind == null || !isAccurance || aimCell == AimSnap.NoCell) return;
            if (!ServiceLocator.Services.TryGet(out ObjectSystem objects)) return;

            int id = defaultBlueprintId;
            if (id == 0)
            {
                var blueprints = objects.infoRegistry.blueprints;
                for (int i = 0; i < blueprints.Count && id == 0; i++)
                    if (blueprints[i] != null) id = blueprints[i].Id;
            }
            if (id != 0) humanMind.QueueAct(CreatureAct.Blueprint, aimCell, id);
        }

        [ServerRpc]
        private void PlaceBlueprintRequestServerRpc(long anchorCell, int id)
        {
            BlueprintOutcome outcome = ProfileAuthorityReady && aimComponent != null
                ? ServerPlaceBlueprint(anchorCell, id)
                : new BlueprintOutcome { Refusal = BlueprintRefusal.NotReady, Report = new BlueprintResult { Failed = -1, Result = WorldEditResult.Refused } };

            if (!outcome.Ok) Refuse(anchorCell, EditRefusal.Blueprint, outcome.Report.Result, outcome.Report.Placement);
            PlaceBlueprintResultClientRpc(anchorCell, id, outcome.Report.Placed, outcome.Report.Failed,
                (byte)outcome.Refusal, (byte)outcome.Report.Result, (byte)outcome.Report.Placement, outcome.Spent ?? Array.Empty<int>(), OwnerTarget());
        }

        private BlueprintOutcome ServerPlaceBlueprint(long anchorCell, int id)
        {
            bool active = playerEntity != null && !playerEntity.IsDisposed && playerEntity.IsActive.Value;
            if (active)
            {
                MortalityComponent mortality = mortalityComponent ??= playerEntity.GetEntityComponent<MortalityComponent>();
                if (mortality != null && mortality.IsDead) active = false;
            }

            ServiceLocator.Services.TryGet(out MapGenerator generator);
            ServiceLocator.Services.TryGet(out ObjectSystem objects);
            Vector3 self = transform.position;
            float limit = aimComponent.CrosshairDistance + reachTolerance + LatencyCompensation();

            BlueprintOutcome outcome = PlayerBlueprint.Try(ref editBudget, Time.unscaledTimeAsDouble, editRate, editBurst, active,
                generator, objects != null ? objects.infoRegistry : null, UsesLedger ? ledger : null,
                new float2(self.x, self.z), limit, anchorCell, id, ServerStock, Roll,
                TerrainPhysicsResolver.FeetHeight(self.y, characterHalfHeight), verticalBuildReach);

            BlueprintInfo placed = outcome.Report.Placed > 0 ? objects.infoRegistry.GetBlueprint(id) : null;
            for (int i = 0; i < outcome.Report.Placed; i++)
            {
                long cell = WorldEdits.BlueprintCellPos(anchorCell, placed.CellAt(i).Offset);
                AwardPut(placed.CellAt(i).ObjectId, new float2(Position2Int.GetX(cell), Position2Int.GetY(cell)));
            }
            return outcome;
        }

        [ClientRpc]
        private void PlaceBlueprintResultClientRpc(long anchor, int id, int placed, int failed, byte refusal, byte edit, byte placement, int[] spent,
            ClientRpcParams rpcParams = default)
        {
            entityEventBus?.Invoke(playerEntity, new PlaceBlueprintResultEvent
            {
                Anchor = anchor, BlueprintId = id, Placed = placed, Failed = failed, Refusal = refusal, Edit = edit, Placement = placement, Spent = spent
            });
        }
    }
}
