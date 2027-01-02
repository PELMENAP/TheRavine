using Unity.Mathematics;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

using TheRavine.Base;
using TheRavine.ObjectControl;
using TheRavine.SFX.Audio;
using TheRavine.ViewControl;

namespace TheRavine.EntityControl
{
    // The client sends the act and its direction; the target, the price and the damage are the server's.
    public partial class PlayerController
    {
        [SerializeField, Min(0.05f)] private float doubleClickSeconds = 0.25f;
        [SerializeField] private float fightRate = 4f, fightBurst = 6f;
        [SerializeField, Min(0f)] private float strikeChargeSlack = 0.2f;
        [Tooltip("A click this near to the middle of a creature, in metres, aims at it.")]
        [SerializeField, Min(0f)] private float pointerReach = 3f;
        private RateBudget fightBudget;
        private StrikeClicks strikeClicks;
        private WaitingBlow waitingBlow;
        private EntityModel clickedTarget;
        private bool charging;
        private double lastBlowTime;
        private float lungeHeld;
        private bool lunging;
        private float2 lungeAim;
        private float lungeLeft, lungeSpeed;
        private HuntTarget lungePrey;
        private float2 knockbackVelocity;
        private float knockbackLeft, knockbackDuration;

        private bool TryConsumeFight()
        {
            if (fightBudget.TryConsume(Time.unscaledTimeAsDouble, fightRate, fightBurst)) return true;

            refusedEdits++;
            return false;
        }

        internal void ApplyKnockback(float2 direction, float speed, float seconds)
        {
            if (!(speed > 0f) || !(seconds > 0f) || math.lengthsq(direction) < 1e-6f) return;
            knockbackVelocity = math.normalizesafe(direction) * speed;
            knockbackDuration = seconds;
            knockbackLeft = seconds;
        }

        private void OnViewPress(AEntity sender, ViewPress e)
        {
            if (e.OverUi || !CanControl || humanMind == null || AimRaised) return;
            strikeClicks.Press(Time.unscaledTimeAsDouble);
            if (waitingBlow.IsWaiting)
            {
                // The blow that is held now takes the place of the one that waits.
                waitingBlow.Clear();
                entityEventBus.Invoke(playerEntity, new BlowWaitsEvent());
            }
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && (keyboard.leftShiftKey.isPressed || keyboard.qKey.isPressed)) return;
            if (!SimulationRules.Active.StrikeChargeEnabled) return;
            charging = true;
            entityEventBus.Invoke(playerEntity, new StrikeChargeEvent { Active = true });
        }

        private void OnViewPressLost(AEntity sender, ViewPressLost e)
        {
            strikeClicks.Drop();
            EndCharge(-1f);
        }

        private void EndCharge(float seconds)
        {
            if (!charging) return;
            charging = false;
            entityEventBus?.Invoke(playerEntity, new StrikeChargeEvent { Held = seconds });
        }

        // The curve of the blow that is held; the server takes that of the thing it knows in the hands.
        public bool TryReadCharge(out StrikeCharge charge)
        {
            charge = default;
            if (!charging) return false;
            bool weapon = netHeldObject.Value != HeldFlame.None && ServiceLocator.Services.TryGet(out ObjectSystem objects)
                && new HeldThing(objects.GetInfo(HeldFlame.ObjectOf(netHeldObject.Value)), default).IsWeapon;
            var curve = SimulationRules.Active.ChargeOf(strikeClicks.IsSecond, weapon);
            if (skillGraph != null) curve.seconds /= skillGraph.Modifiers.ChargeRate;
            charge = new StrikeCharge(curve, strikeClicks.HeldAt(Time.unscaledTimeAsDouble));
            return true;
        }

        private void StrikeClick(Vector2 screen)
        {
            if (!CanControl || humanMind == null)
            {
                OnViewPressLost(null, default);
                return;
            }
            float2 aim = AimFrom(screen, out EntityModel target);
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && (keyboard.leftShiftKey.isPressed || keyboard.qKey.isPressed))
            {
                strikeClicks.Cancel();
                EndCharge(-1f);
                humanMind.QueueFight(keyboard.leftShiftKey.isPressed ? FightAct.Guard : FightAct.Dodge, aim);
                return;
            }
            bool now = strikeClicks.Release(Time.unscaledTimeAsDouble, doubleClickSeconds, aim, out FightAct act, out float seconds);
            EndCharge(seconds);
            clickedTarget = target;
            if (now) HoldBlow(act, aim, seconds);
        }

        private void HoldBlow(FightAct act, float2 aim, float seconds)
        {
            waitingBlow.Set(Time.timeAsDouble, act, aim, seconds, clickedTarget);
            clickedTarget = null;
            ShowWaiting();
        }

        private void ShowWaiting()
        {
            double left = waitingBlow.Left(Time.timeAsDouble);
            if (left > 0d) entityEventBus?.Invoke(playerEntity, new BlowWaitsEvent { Act = (byte)waitingBlow.Act, Seconds = (float)left });
        }

        private void QueueDueStrike()
        {
            if (strikeClicks.TryTake(Time.unscaledTimeAsDouble, out float2 aim, out float seconds)) HoldBlow(FightAct.Strike, aim, seconds);
            if (!waitingBlow.TryTake(Time.timeAsDouble)) return;
            // The target may have moved while the blow waited.
            float2 direction = waitingBlow.Aim;
            EntityModel target = waitingBlow.Target;
            if (target != null && !target.IsDisposed && !target.IsDeathPending) direction = AimAt(target.Position2D, direction);
            humanMind.QueueFight(waitingBlow.Act, direction, waitingBlow.Held);
        }

        private float2 AimAt(float2 place, float2 fallback)
        {
            Vector3 self = transform.position;
            return math.normalizesafe(place - new float2(self.x, self.z), fallback);
        }

        // From the body to the clicked creature, else to the clicked place on the plane of the feet: a creature stands above that plane,
        // so the place behind its picture can lie on the other side of the player.
        private float2 AimFrom(Vector2 screen, out EntityModel target)
        {
            target = null;
            Vector3 self = transform.position;
            float2 ahead = ViewOrientation.ToWorld(new float2(0f, 1f));
            if (playerCamera == null) return ahead;

            Ray ray = playerCamera.ScreenPointToRay(screen);
            if (playerEntity is PlayerEntity player && player.Body != null && ServiceLocator.Services.TryGet(out EntitySpatialGrid grid))
            {
                float reach = player.StrikeReach + SimulationRules.Active.LungeDistance;
                target = PlayerFight.UnderPointer(player.Body, grid, self, ray.origin, ray.direction, reach, pointerReach, in SimulationRules.Frame);
                if (target != null) return AimAt(target.Position2D, ahead);
            }

            float feet = TerrainPhysicsResolver.FeetHeight(self.y, characterHalfHeight);
            if (ray.direction.y > -1e-4f) return math.normalizesafe(new float2(ray.direction.x, ray.direction.z), ahead);
            Vector3 hit = ray.GetPoint((feet - ray.origin.y) / ray.direction.y);
            return math.normalizesafe(new float2(hit.x - self.x, hit.z - self.z), ahead);
        }

        public bool RequestFight(FightAct act) => RequestFight(act, ViewOrientation.ToWorld(new float2(0f, 1f)), 0f);

        public bool RequestFight(FightAct act, float2 aim, float seconds)
        {
            if (!CanControl) return false;
            FightRequestServerRpc((byte)act, new Vector2(aim.x, aim.y), seconds);
            return true;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void FightRequestServerRpc(byte act, Vector2 aim, float seconds)
        {
            if (!ProfileAuthorityReady || !TryConsumeFight()) return;
            if (act >= (byte)FightAct.Count || !math.isfinite(aim.x) || !math.isfinite(aim.y) || !math.isfinite(seconds)) return;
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
                    ResolveStrike(player, FightAct.Strike, direction, AllowedHold(seconds, false));
                    break;
                case FightAct.Lunge:
                    BeginLunge(player, direction, AllowedHold(seconds, true));
                    break;
                default:
                    FightResult braced = player.TryBrace(PlayerFight.StanceOf(kind));
                    if (braced == FightResult.Done) FightPoseClientRpc(act, default, 0f);
                    FightResultClientRpc(act, (byte)braced, player.WaitFor(kind), OwnerTarget());
                    break;
            }
        }

        // No hold is longer than the time since the last blow, as with the charge of a jump.
        private float AllowedHold(float seconds, bool dashed)
        {
            float longest = SimulationRules.Active.ChargeOf(dashed, held.IsWeapon).seconds;
            return longest * JumpChargeLimit.Clamp(seconds / longest, Time.unscaledTimeAsDouble - lastBlowTime, longest, strikeChargeSlack);
        }

        private void BeginLunge(PlayerEntity player, float2 aim, float seconds)
        {
            FightResult ready = player.CheckStrike(true);
            if (ready != FightResult.Done)
            {
                FightResultClientRpc((byte)FightAct.Lunge, (byte)ready, player.WaitFor(FightAct.Lunge), OwnerTarget());
                return;
            }

            lungePrey = player.BeginLunge(LatencyCompensation(), MoveSpeedNow(), ref aim, out lungeSpeed);
            lungeAim = aim;
            lungeHeld = seconds;
            lungeLeft = SimulationRules.Active.LungeDistance;
            lunging = lungeSpeed > 0f;
            FightPoseClientRpc((byte)FightAct.Lunge, new Vector2(aim.x, aim.y), player.StrikeReach + lungeLeft);
            if (!lunging) ResolveStrike(player, FightAct.Lunge, aim, seconds);
        }

        // What the body runs at by itself, or faster if it already does.
        private float MoveSpeedNow()
            => math.max(CurrentSpeed, movementComponent.BaseSpeed * (skillGraph != null ? skillGraph.Modifiers.Speed : 1f) * AgeSpeedMul());

        // The dash of an agent: straight at the target until contact or the end of the distance, measured along the ground; then the blow.
        // The slope does not slow it; what cannot be walked stops it in TerrainPhysicsResolver.
        private bool StepLunge(float dt, out float2 velocity)
        {
            velocity = float2.zero;
            if (!lunging) return false;
            if (playerEntity is not PlayerEntity player)
            {
                lunging = false;
                return false;
            }

            if (lungeLeft > 0f && !player.InContact(in lungePrey))
            {
                velocity = lungeAim * (math.min(lungeSpeed, lungeLeft / math.max(dt, 1e-4f)) * terrainResolver.AlongGround(lungeAim));
                lungeLeft -= lungeSpeed * dt;
                return true;
            }

            lunging = false;
            lungePrey = default;
            ResolveStrike(player, FightAct.Lunge, lungeAim, lungeHeld);
            return false;
        }

        private void ResolveStrike(PlayerEntity player, FightAct act, float2 aim, float seconds)
        {
            float reach = player.StrikeReach;
            FightResult result = player.Strike(aim, LatencyCompensation(), act == FightAct.Lunge, seconds, out StrikeReport report);
            if (result <= FightResult.Kin) lastBlowTime = Time.unscaledTimeAsDouble;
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
            bool waits = false;
            if (act <= (byte)FightAct.Lunge)
            {
                waits = result == (byte)FightResult.Recovering && waitingBlow.Return(Time.timeAsDouble, ready);
                if (!waits) waitingBlow.Ready(Time.timeAsDouble, ready);
            }
            FightView view = FightView.Shared;
            if (view != null)
            {
                if (!waits) view.ShowResult(transform.position, (FightResult)result);
                // A refusal tells the rest of a wait whose ring is already there.
                if (ready > 0f && result != (byte)FightResult.Recovering) view.ShowRecovery(transform, characterHalfHeight, (FightAct)act, ready);
            }
            entityEventBus?.Invoke(playerEntity, new FightResultEvent { Act = act, Result = result, Ready = ready });
            if (waits) ShowWaiting();
        }
    }
}
