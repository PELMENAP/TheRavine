using Unity.Mathematics;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

using TheRavine.Base;
using TheRavine.SFX.Audio;
using TheRavine.ViewControl;

namespace TheRavine.EntityControl
{
    // The client sends the act and its direction; the target, the price and the damage are the server's.
    public partial class PlayerController
    {
        [SerializeField, Min(0.05f)] private float doubleClickSeconds = 0.25f;
        [SerializeField] private float fightRate = 4f, fightBurst = 6f;
        private RateBudget fightBudget;
        private StrikeClicks strikeClicks;
        private bool lunging;
        private float2 lungeAim;
        private float lungeLeft, lungeSpeed;
        private HuntTarget lungePrey;

        private bool TryConsumeFight()
        {
            if (fightBudget.TryConsume(Time.unscaledTimeAsDouble, fightRate, fightBurst)) return true;

            refusedEdits++;
            return false;
        }

        private void StrikeClick(Vector2 screen)
        {
            if (!CanControl || humanMind == null) return;
            float2 aim = AimFrom(screen);
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && (keyboard.leftShiftKey.isPressed || keyboard.qKey.isPressed))
            {
                strikeClicks.Cancel();
                humanMind.QueueFight(keyboard.leftShiftKey.isPressed ? FightAct.Guard : FightAct.Dodge, aim);
            }
            else if (strikeClicks.Click(Time.unscaledTimeAsDouble, doubleClickSeconds, aim)) humanMind.QueueFight(FightAct.Lunge, aim);
        }

        private void QueueDueStrike()
        {
            if (strikeClicks.TryTake(Time.unscaledTimeAsDouble, out float2 aim)) humanMind.QueueFight(FightAct.Strike, aim);
        }

        // From the body to the clicked place on the plane of its feet.
        private float2 AimFrom(Vector2 screen)
        {
            Vector3 self = transform.position;
            float2 ahead = ViewOrientation.ToWorld(new float2(0f, 1f));
            if (playerCamera == null) return ahead;

            Ray ray = playerCamera.ScreenPointToRay(screen);
            float feet = TerrainPhysicsResolver.FeetHeight(self.y, characterHalfHeight);
            if (ray.direction.y > -1e-4f) return math.normalizesafe(new float2(ray.direction.x, ray.direction.z), ahead);
            Vector3 hit = ray.GetPoint((feet - ray.origin.y) / ray.direction.y);
            return math.normalizesafe(new float2(hit.x - self.x, hit.z - self.z), ahead);
        }

        public bool RequestFight(FightAct act) => RequestFight(act, ViewOrientation.ToWorld(new float2(0f, 1f)));

        public bool RequestFight(FightAct act, float2 aim)
        {
            if (!CanControl) return false;
            FightRequestServerRpc((byte)act, new Vector2(aim.x, aim.y));
            return true;
        }

        [ServerRpc]
        private void FightRequestServerRpc(byte act, Vector2 aim)
        {
            if (!ProfileAuthorityReady || !TryConsumeFight()) return;
            if (act >= (byte)FightAct.Count || !math.isfinite(aim.x) || !math.isfinite(aim.y)) return;
            float2 direction = math.normalizesafe(new float2(aim.x, aim.y));
            if (math.lengthsq(direction) < 0.5f || playerEntity is not PlayerEntity player) return;

            var kind = (FightAct)act;
            if (lunging)
            {
                FightResultClientRpc(act, (byte)FightResult.Recovering, player.WaitFor(kind), OwnerTarget());
                return;
            }
            switch (kind)
            {
                case FightAct.Strike:
                    ResolveStrike(player, FightAct.Strike, direction);
                    break;
                case FightAct.Lunge:
                    BeginLunge(player, direction);
                    break;
                default:
                    FightResult braced = player.TryBrace(PlayerFight.StanceOf(kind));
                    if (braced == FightResult.Done) FightPoseClientRpc(act, default, 0f);
                    FightResultClientRpc(act, (byte)braced, player.WaitFor(kind), OwnerTarget());
                    break;
            }
        }

        private void BeginLunge(PlayerEntity player, float2 aim)
        {
            FightResult ready = player.CheckStrike(true);
            if (ready != FightResult.Done)
            {
                FightResultClientRpc((byte)FightAct.Lunge, (byte)ready, player.WaitFor(FightAct.Lunge), OwnerTarget());
                return;
            }

            lungePrey = player.BeginLunge(LatencyCompensation(), ref aim, out lungeSpeed);
            lungeAim = aim;
            lungeLeft = SimulationRules.Frame.DashDistance;
            lunging = lungeSpeed > 0f;
            FightPoseClientRpc((byte)FightAct.Lunge, new Vector2(aim.x, aim.y), player.StrikeReach);
            if (!lunging) ResolveStrike(player, FightAct.Lunge, aim);
        }

        // The dash of an agent: straight at the target until contact, the end of the distance or a slope; then the blow.
        private bool StepLunge(float dt, float terrainModifier, out float2 velocity)
        {
            velocity = float2.zero;
            if (!lunging) return false;
            if (playerEntity is not PlayerEntity player)
            {
                lunging = false;
                return false;
            }

            if (lungeLeft > 0f && terrainModifier > 0f && !player.InContact(in lungePrey))
            {
                velocity = lungeAim * math.min(lungeSpeed, lungeLeft / math.max(dt, 1e-4f));
                lungeLeft -= lungeSpeed * dt;
                return true;
            }

            lunging = false;
            lungePrey = default;
            ResolveStrike(player, FightAct.Lunge, lungeAim);
            return false;
        }

        private void ResolveStrike(PlayerEntity player, FightAct act, float2 aim)
        {
            float reach = player.StrikeReach;
            FightResult result = player.Strike(aim, LatencyCompensation(), act == FightAct.Lunge, out StrikeReport report);
            if (result <= FightResult.Kin && act == FightAct.Strike) FightPoseClientRpc((byte)act, new Vector2(aim.x, aim.y), reach);
            if (result == FightResult.Done && !report.Silent) ShowBlow(report.Blow.Outcome, report.At, report.Blow.Damage, false);
            FightResultClientRpc((byte)act, (byte)result, player.WaitFor(act), OwnerTarget());
        }

        // The numbers of a fight a player takes part in; fights between agents stay silent.
        internal void ShowBlow(BlowOutcome outcome, float3 at, float amount, bool onSelf)
        {
            if (!IsServer || !IsSpawned) return;
            FightBlowClientRpc((byte)outcome, at, amount, onSelf);
        }

        [ClientRpc]
        private void FightPoseClientRpc(byte act, Vector2 aim, float reach)
        {
            if (act >= (byte)FightAct.Count) return;
            var kind = (FightAct)act;
            if (kind <= FightAct.Lunge) WorldContactAudio.SubmitAct(SoundCue.Attack, transform.position);
            FightView view = FightView.Shared;
            if (view != null) view.ShowPose(transform, characterHalfHeight, kind, new float2(aim.x, aim.y), reach);
        }

        [ClientRpc]
        private void FightBlowClientRpc(byte outcome, Vector3 at, float amount, bool onSelf)
        {
            if (outcome > (byte)BlowOutcome.Caught || !math.isfinite(amount)) return;
            FightView view = FightView.Shared;
            if (view != null) view.ShowBlow((BlowOutcome)outcome, at, amount, onSelf && IsOwner);
        }

        [ClientRpc]
        private void FightResultClientRpc(byte act, byte result, float ready, ClientRpcParams rpcParams = default)
        {
            if (act >= (byte)FightAct.Count || result > (byte)FightResult.NotReady) return;
            if (!math.isfinite(ready)) ready = 0f;
            FightView view = FightView.Shared;
            if (view != null)
            {
                view.ShowResult(transform.position, (FightResult)result);
                // A refusal tells the rest of a wait whose ring is already there.
                if (ready > 0f && result != (byte)FightResult.Recovering) view.ShowRecovery(transform, characterHalfHeight, (FightAct)act, ready);
            }
            entityEventBus?.Invoke(playerEntity, new FightResultEvent { Act = act, Result = result, Ready = ready });
        }
    }
}
