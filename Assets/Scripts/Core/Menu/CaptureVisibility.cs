#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TheRavine.Base
{
    public sealed class CaptureVisibility : System.IDisposable
    {
        private readonly HashSet<Renderer> owned = new();
        private readonly Dictionary<Renderer, (bool off, ShadowCastingMode shadows)> hidden = new();
        private readonly List<Renderer> released = new();

        public int Count => hidden.Count;
        public void BeginRefresh() => owned.Clear();

        public bool Hide(Renderer renderer)
        {
            if (renderer == null || !owned.Add(renderer)) return false;
            bool first = !hidden.ContainsKey(renderer);
            if (first) hidden.Add(renderer, (renderer.forceRenderingOff, renderer.shadowCastingMode));
            if (renderer.shadowCastingMode != ShadowCastingMode.Off) renderer.shadowCastingMode = ShadowCastingMode.Off;
            if (!renderer.forceRenderingOff) renderer.forceRenderingOff = true;
            return first;
        }

        // A pooled attachment may already belong to a different character.
        public void EndRefresh()
        {
            released.Clear();
            foreach (var pair in hidden)
                if (pair.Key == null || !owned.Contains(pair.Key)) released.Add(pair.Key);
            foreach (var renderer in released) RestoreRenderer(renderer);
            released.Clear();
        }

        private void RestoreRenderer(Renderer renderer)
        {
            var state = hidden[renderer];
            hidden.Remove(renderer);
            if (renderer == null) return;
            renderer.forceRenderingOff = state.off;
            renderer.shadowCastingMode = state.shadows;
        }

        public void Dispose()
        {
            BeginRefresh();
            EndRefresh();
        }
    }
}
#endif
