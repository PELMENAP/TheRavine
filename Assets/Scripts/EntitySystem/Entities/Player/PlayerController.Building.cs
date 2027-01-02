using UnityEngine;
using Unity.Mathematics;
using Unity.Netcode;

using TheRavine.Base;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using TheRavine.SFX.Audio;

namespace TheRavine.EntityControl
{
    public partial class PlayerController
    {
        private RateBudget buildBudget;
        [SerializeField] private float buildRate = 3f, buildBurst = 6f;

        public bool RequestBuild()
        {
            if (!IsSpawned || !IsOwner) return false;
            BuildRequestServerRpc();
            return true;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void BuildRequestServerRpc()
        {
            PlayerBuildResult result = PlayerBuildResult.NotReady;
            if (ProfileAuthorityReady && aimComponent != null && playerEntity is PlayerEntity player && !player.IsDisposed && player.IsActive.Value)
                result = ServerBuild(player);
            if (result != PlayerBuildResult.Placed && result != PlayerBuildResult.Mended) Refuse(0L, EditRefusal.Build);
            BuildResultClientRpc((byte)result, OwnerTarget());
        }

        private PlayerBuildResult ServerBuild(PlayerEntity player)
        {
            if (!ServiceLocator.Services.TryGet(out MapGenerator generator) || !ServiceLocator.Services.TryGet(out ObjectSystem objects))
                return PlayerBuildResult.NotReady;
            ServiceLocator.Services.TryGet(out EnergyLedger energy);

            Vector3 self = transform.position;
            float reach = aimComponent.CrosshairDistance + reachTolerance + LatencyCompensation();
            PlayerBuildResult result = UsesLedger
                ? PlayerBuilding.Try(ref buildBudget, Time.unscaledTimeAsDouble, buildRate, buildBurst, player.Body, ledger, new LedgerStock(ledger, objects.infoRegistry),
                    generator, objects.infoRegistry, energy, new float2(self.x, self.z), reach, in SimulationRules.Frame)
                : PlayerBuilding.Try(ref buildBudget, Time.unscaledTimeAsDouble, buildRate, buildBurst, player.Body, null, new UnlimitedStock(),
                    generator, objects.infoRegistry, energy, new float2(self.x, self.z), reach, in SimulationRules.Frame);

            if (result == PlayerBuildResult.Placed)
            {
                skillGraph?.Award(EntityAction.Build, SimulationClock.Time);
                player.Chronicle.Note(Deed.Builder);
            }
            return result;
        }

        [ClientRpc]
        private void BuildResultClientRpc(byte result, ClientRpcParams rpcParams = default)
        {
            if (result == (byte)PlayerBuildResult.Placed || result == (byte)PlayerBuildResult.Mended)
                WorldContactAudio.SubmitAct(SoundCue.Build, transform.position);
            entityEventBus?.Invoke(playerEntity, new BuildResultEvent { Result = result });
        }
    }
}
