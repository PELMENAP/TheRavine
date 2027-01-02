using System.Collections.Generic;
using TMPro;
using Unity.Netcode;
using UnityEngine;

namespace TheRavine.EntityControl
{
    public partial class PlayerController
    {
#if UNITY_EDITOR
        public Camera LocalViewCamera => playerCamera;
        public Light LocalHeldLight => heldLight;

        public void CollectCaptureRoots(List<Transform> roots)
        {
            roots.Clear();
            if (!IsSpawned || !IsOwner) return;
            roots.Add(transform);
            if (playerAnimator != null) roots.Add(playerAnimator.transform);
            roots.Add(crosshair);
            roots.Add(jumpIndicator);
            roots.Add(staminaFill);
            roots.Add(placementOutline?.VisualRoot);
        }
#endif
        private readonly NetworkVariable<byte> netPattern = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        internal byte PatternCode => netPattern.Value;
        private readonly CreatureTint bodyTint = new();
        private bool bodyTintBound;

        private void UpdateBodyTint()
        {
            if (!IsServer || !IsSpawned) return;
            var body = (playerEntity as PlayerEntity)?.Body;
            byte code = body != null && body.IsAvailable ? body.Colony?.PatternCode ?? 0 : (byte)0;
            if (netPattern.Value != code) netPattern.Value = code;
            if (body == null) return;
            if (!bodyTintBound)
            {
                bodyTintBound = true;
                bodyTint.Bind(CollectBodyRenderers());
            }
            bodyTint.Apply(ColonyState.PhenotypeId(body.Colony), body.AgeFraction);
        }

        private Renderer[] CollectBodyRenderers()
        {
            Transform root = playerAnimator != null ? playerAnimator.transform : transform;
            SpriteRenderer[] sprites = root.GetComponentsInChildren<SpriteRenderer>(true);
            var renderers = new List<Renderer>(sprites.Length);
            for (int i = 0; i < sprites.Length; i++)
            {
                Transform t = sprites[i].transform;
                if (IsPartOf(t, jumpIndicator) || IsPartOf(t, staminaFill) || IsPartOf(t, crosshair)) continue;
                if (sprites[i].GetComponent<TMP_Text>() != null) continue;
                renderers.Add(sprites[i]);
            }
            return renderers.ToArray();
        }

        private static bool IsPartOf(Transform candidate, Transform owner) => owner != null && candidate.IsChildOf(owner);
    }
}
