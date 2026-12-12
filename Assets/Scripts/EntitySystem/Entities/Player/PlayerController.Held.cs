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

        private readonly NetworkVariable<ushort> netHeldObject = new(HeldFlame.None);
        private RateBudget heldBudget;
        private IInventoryItemInfo heldItem;
        private double heldSendTime;
        private Light heldLight;

        public bool HoldsFlame => netHeldObject.Value != HeldFlame.None;

        private void SubscribeHeld()
        {
            netHeldObject.OnValueChanged += OnHeldChanged;
            ApplyHeldLight(HoldsFlame);
        }

        private void UnsubscribeHeld()
        {
            netHeldObject.OnValueChanged -= OnHeldChanged;
            if (heldLight != null) Destroy(heldLight.gameObject);
            heldLight = null;
        }

        private void OnHeldChanged(ushort previous, ushort current) => ApplyHeldLight(current != HeldFlame.None);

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
            double now = Time.unscaledTimeAsDouble;
            if (!HeldFlame.NeedsRequest(wanted, netHeldObject.Value, now, heldSendTime)) return;
            heldSendTime = now + heldResendSeconds;
            SetHeldServerRpc(wanted);
        }

        private void TickHeldServer()
        {
            if (netHeldObject.Value == HeldFlame.None) return;
            bool dead = !TryGetMortality(out MortalityComponent mortality) || mortality.IsDead;
            if (dead || (UsesLedger && (heldItem == null || ledger.Count(heldItem) < 1))) ClearHeld();
        }

        private void ClearHeld()
        {
            heldItem = null;
            netHeldObject.Value = HeldFlame.None;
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
        private void SetHeldServerRpc(int objectId)
        {
            if (!ProfileAuthorityReady || !TryConsumeHeld()) return;
            netHeldObject.Value = ResolveHeld(objectId);
        }

        private ushort ResolveHeld(int objectId)
        {
            heldItem = null;
            if ((uint)objectId > ushort.MaxValue || objectId == HeldFlame.None) return HeldFlame.None;
            if (!TryGetMortality(out MortalityComponent mortality) || mortality.IsDead) return HeldFlame.None;
            if (!ServiceLocator.Services.TryGet(out ObjectSystem objects)) return HeldFlame.None;

            ObjectInfo info = objects.GetInfo(objectId);
            if (HeldFlame.Validate(info, UsesLedger ? ledger : null) != HeldFlameResult.Ok) return HeldFlame.None;
            heldItem = info.InventoryItemInfo;
            return (ushort)objectId;
        }
    }
}
