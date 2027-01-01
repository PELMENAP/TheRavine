using UnityEngine;
using TheRavine.ViewControl;

namespace TheRavine.SFX.Audio
{
    public sealed class WorldAudioListener
    {
        private const int SuspendedCapacity = 8;
        private const double RescanSeconds = 1d;

        private readonly AudioListener own;
        private readonly Transform root;
        private readonly AudioListener[] suspended = new AudioListener[SuspendedCapacity];
        private Transform body;
        private float headOffset;
        private bool hasHeadOffset;
        private int suspendedCount;
        private double nextScan;

        public WorldAudioListener(Transform parent)
        {
            var go = new GameObject("WorldAudioListener");
            go.SetActive(false);
            go.transform.SetParent(parent, false);
            own = go.AddComponent<AudioListener>();
            own.enabled = false;
            go.SetActive(true);
            root = go.transform;
        }

        public bool IsBound => (object)body != null;
        public bool BodyAlive => body != null;
        public Transform Body => body;
        public Vector3 Position { get; private set; }
        public bool HasHeadOffset => hasHeadOffset;
        public float HeadOffset => headOffset;
        public Vector3 HeadPosition => Position + Vector3.up * headOffset;

        public void Bind(Transform target, float headOffset = -1f)
        {
            if (target == null) return;
            body = target;
            SetHeadOffset(headOffset);
            Position = target.position;
            Place();
            nextScan = 0d;
            Suspend();
            own.enabled = true;
        }

        public void SetHeadOffset(float value)
        {
            hasHeadOffset = value >= 0f;
            headOffset = hasHeadOffset ? value : 0f;
        }

        public void Unbind()
        {
            body = null;
            hasHeadOffset = false;
            headOffset = 0f;
            own.enabled = false;
            Restore();
        }

        public float Tick(double unscaledNow)
        {
            if (body == null) return 0f;

            Vector3 previous = Position;
            SnapToBody();
            if (unscaledNow >= nextScan)
            {
                nextScan = unscaledNow + RescanSeconds;
                Suspend();
            }
            return (Position - previous).magnitude;
        }

        internal void SnapToBody()
        {
            if (body == null) return;
            Position = body.position;
            Place();
        }

        private void Place()
        {
            root.SetPositionAndRotation(Position, ViewOrientation.YawRotation);
        }

        private void Suspend()
        {
            AudioListener[] all = Object.FindObjectsByType<AudioListener>();
            for (int i = 0; i < all.Length; i++)
            {
                AudioListener other = all[i];
                if (other == own || !other.enabled) continue;
                other.enabled = false;
                if (suspendedCount < SuspendedCapacity) suspended[suspendedCount++] = other;
            }
        }

        private void Restore()
        {
            for (int i = 0; i < suspendedCount; i++)
            {
                if (suspended[i] != null) suspended[i].enabled = true;
                suspended[i] = null;
            }
            suspendedCount = 0;
        }

        public void Dispose()
        {
            Unbind();
            if (root != null) Object.Destroy(root.gameObject);
        }
    }
}
