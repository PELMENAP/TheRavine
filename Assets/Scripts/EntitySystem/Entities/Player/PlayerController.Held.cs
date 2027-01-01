using Unity.Netcode;
using UnityEngine;

using TheRavine.Base;
using TheRavine.ObjectControl;

namespace TheRavine.EntityControl
{
    public partial class PlayerController
    {
        [SerializeField] private float heldRate = 4f, heldBurst = 4f;
        [SerializeField, Min(0.1f)] private float heldResendSeconds = 0.5f;
        [SerializeField] private Color heldLightColor = new(1f, 0.62f, 0.28f);
        [SerializeField, Min(0f)] private float heldLightRange = 8f;
        [SerializeField, Min(0f)] private float heldLightIntensity = 2f;
        [SerializeField] private Vector3 heldLightOffset = new(0f, 1.2f, 0f);

        private readonly NetworkVariable<int> netHeldObject = new(HeldFlame.None);
        private readonly NetworkVariable<bool> netHeldFlame = new();
        private RateBudget heldBudget;
        private HeldThing held;
        private PlayerBody handBody;
        private double heldSendTime;
        private Light heldLight;

        public bool HoldsFlame => netHeldFlame.Value;

        private void SubscribeHeld()
        {
            netHeldFlame.OnValueChanged += OnHeldChanged;
            ApplyHeldLight(HoldsFlame);
        }

        private void UnsubscribeHeld()
        {
            netHeldFlame.OnValueChanged -= OnHeldChanged;
            if (heldLight != null) Destroy(heldLight.gameObject);
            heldLight = null;
        }

        private void OnHeldChanged(bool previous, bool current) => ApplyHeldLight(current);

        private void ApplyHeldLight(bool on)
        {
            if (on && heldLight == null) heldLight = CreateHeldLight();
            if (heldLight != null) heldLight.enabled = on;
        }

        private Light CreateHeldLight()
        {
            var go = new GameObject("HeldFlameLight");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = heldLightOffset;
            Light light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.shadows = LightShadows.None;
            light.color = heldLightColor;
            light.range = heldLightRange;
            light.intensity = heldLightIntensity;
            return light;
        }

        private void UpdateHeldRequest()
        {
            if (!IsSpawned) return;
            int wanted = ServiceLocator.Services.TryGet(out IPlacementSource placement) ? placement.ActiveHeldObjectId : -1;
            ItemQuality quality = wanted >= 0 ? placement.ActiveHeldQuality : ItemQuality.Sound;
            double now = Time.unscaledTimeAsDouble;
            if (!HeldFlame.NeedsRequest(wanted >= 0 ? HeldFlame.KeyOf(wanted, quality) : -1, netHeldObject.Value, now, heldSendTime)) return;
            heldSendTime = now + heldResendSeconds;
            SetHeldServerRpc(wanted, quality.Flaw, quality.Defect);
        }

        private void TickHeldServer()
        {
            if (netHeldObject.Value == HeldFlame.None) return;
            bool dead = !TryGetMortality(out MortalityComponent mortality) || mortality.IsDead;
            if (dead || (UsesLedger && ledger.Count(held.Info != null ? held.Info.InventoryItemInfo : null, held.Quality) < 1)) ClearHeld();
        }

        private void ClearHeld() => TakeInHand(default);

        private void TakeInHand(in HeldThing thing)
        {
            held = thing;
            netHeldObject.Value = thing.Info != null ? HeldFlame.KeyOf(thing.Info.Id, thing.Quality) : HeldFlame.None;
            netHeldFlame.Value = thing.IsFlame;
            PlayerBody body = (playerEntity as PlayerEntity)?.Body;
            if (body == null) return;
            if (!ReferenceEquals(body, handBody)) (handBody = body).BindHandBreak(OnHandBroke);
            body.SetHand(in thing);
        }

        private void OnHandBroke() => LoseUnit(held.Info, held.Quality);

        // One block mined is one use of the tool: of the unit in the hands, else of the one the server would spend first.
        private void WearTool(ObjectInfo tool)
        {
            ItemQuality quality = ItemQuality.Sound;
            if (ReferenceEquals(held.Info, tool)) quality = held.Quality;
            else ServerStock?.TryWorst(tool.InventoryItemInfo.id, out quality);
            if (new HeldThing(tool, quality).MiningBreaks(Roll() / (skillGraph != null ? skillGraph.Modifiers.ToolWear : 1f))) LoseUnit(tool, quality);
        }

        private void LoseUnit(ObjectInfo info, ItemQuality quality)
        {
            if (info == null || info.InventoryItemInfo == null) return;
            if (UsesLedger) ledger.TryDebit(info.InventoryItemInfo, 1, quality);
            ThingBrokeClientRpc(info.Id, quality.Flaw, quality.Defect, OwnerTarget());
            // The host has just taken the unit out of its own inventory by that answer.
            if (ReferenceEquals(held.Info, info) && (ServerStock?.CountOf(info.InventoryItemInfo.id, quality) ?? 0) < 1) ClearHeld();
        }

        [ClientRpc]
        private void ThingBrokeClientRpc(ushort objectId, byte flaw, byte defect, ClientRpcParams rpcParams = default)
        {
            if (IsOwner) entityEventBus?.Invoke(playerEntity, new ThingBrokeEvent { ObjectId = objectId, Flaw = flaw, Defect = defect });
        }

        private bool TryGetMortality(out MortalityComponent mortality)
        {
            if (playerEntity == null || playerEntity.IsDisposed || !playerEntity.IsActive.Value)
            {
                mortality = null;
                return false;
            }
            mortality = mortalityComponent ??= playerEntity.GetEntityComponent<MortalityComponent>();
            return mortality != null;
        }

        private bool TryConsumeHeld()
        {
            if (heldBudget.TryConsume(Time.unscaledTimeAsDouble, heldRate, heldBurst)) return true;

            refusedEdits++;
            return false;
        }

        [ServerRpc]
        private void SetHeldServerRpc(int objectId, byte flaw, byte defect)
        {
            if (!ProfileAuthorityReady || !TryConsumeHeld()) return;
            TakeInHand(ResolveHeld(objectId, flaw, defect));
        }

        private HeldThing ResolveHeld(int objectId, byte flaw, byte defect)
        {
            if ((uint)objectId > ushort.MaxValue || objectId == HeldFlame.None || !ItemQuality.IsValid(flaw, defect)) return default;
            if (!TryGetMortality(out MortalityComponent mortality) || mortality.IsDead) return default;
            if (!ServiceLocator.Services.TryGet(out ObjectSystem objects)) return default;

            ObjectInfo info = objects.GetInfo(objectId);
            var quality = new ItemQuality(flaw, defect);
            return HeldFlame.Validate(info, UsesLedger ? ledger : null, quality) == HeldFlameResult.Ok ? new HeldThing(info, quality) : default;
        }
    }
}
