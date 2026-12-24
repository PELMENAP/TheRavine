using Unity.Netcode;
using UnityEngine;

using TheRavine.Base;

namespace TheRavine.EntityControl
{
    public partial class PlayerController
    {
        private RateBudget restBudget;
        [SerializeField] private float restRate = 2f, restBurst = 4f;
        private bool ownerResting;
        private float ownerBreath;

        public bool OwnerResting => ownerResting;

        public bool RequestRest()
        {
            if (!IsSpawned || !IsOwner) return false;
            RestRequestServerRpc(!ownerResting);
            return true;
        }

        [ServerRpc]
        private void RestRequestServerRpc(bool wantRest)
        {
            RestResult result = RestResult.NotReady;
            bool resting = false;
            if (playerEntity is PlayerEntity player && !player.IsDisposed)
            {
                resting = player.Resting;
                if (ProfileAuthorityReady && TryConsumeRest())
                {
                    result = ServerRest(player, wantRest);
                    resting = player.Resting;
                }
            }
            RestResultClientRpc((byte)result, resting, OwnerTarget());
        }

        private bool TryConsumeRest()
        {
            if (restBudget.TryConsume(Time.unscaledTimeAsDouble, restRate, restBurst)) return true;

            refusedEdits++;
            return false;
        }

        private static RestResult ServerRest(PlayerEntity player, bool wantRest)
        {
            if (player.Resting == wantRest) return wantRest ? RestResult.Started : RestResult.Ended;
            return player.ToggleRest();
        }

        // The server ended a rest on its own: a move above the minimum, hunger or death.
        public void NotifyRest(byte result, bool resting)
        {
            if (!IsServer || !IsSpawned) return;
            RestResultClientRpc(result, resting, OwnerTarget());
        }

        private void EndRestOnMove(float speed)
        {
            if (playerEntity is PlayerEntity player && player.NoteMoveRequest(speed, movementMinimum))
                NotifyRest((byte)RestResult.Ended, false);
        }

        [ClientRpc]
        private void RestResultClientRpc(byte result, bool resting, ClientRpcParams rpcParams = default)
        {
            if (result > (byte)RestResult.NotReady) return;
            if (resting && !ownerResting) ownerBreath = 0f;
            ownerResting = resting;
            entityEventBus?.Invoke(playerEntity, new RestResultEvent { Result = result, Resting = resting });
        }
    }
}
