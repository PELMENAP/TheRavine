using Unity.Mathematics;
using UnityEngine;

namespace TheRavine.Generator
{
    public sealed class LeafParticleEmitter : MonoBehaviour
    {
        [SerializeField] private ParticlePreset preset;
        [SerializeField] private Vector3 boxOffset;
        [SerializeField] private Vector3 boxSize = new(10f, 20f, 10f);
        [Min(0f)] [SerializeField] private float emissionRate = 5f;
        [Min(1)] [SerializeField] private int maxParticles = 20;
        [SerializeField] private bool dynamicTransform;

        private ParticleService _service;
        private int _channelKey;
        private int _handle = -1;
        private Vector3 _lastWorldPos;

        public ParticlePreset Preset => preset;
        public Vector3 BoxOffset => boxOffset;
        public Vector3 BoxSize => boxSize;
        public float EmissionRate => emissionRate;
        public int MaxParticles => maxParticles;

        private Vector3 WorldCenter => transform.TransformPoint(boxOffset);

        private void OnEnable()
        {
            _service = ParticleService.GetOrCreate();
            if (_service == null) return;

            _lastWorldPos = WorldCenter;
            _handle = _service.Register(
                preset,
                _lastWorldPos,
                Vector3.Scale(boxSize, AbsVector(transform.lossyScale)),
                emissionRate,
                maxParticles,
                dynamicTransform ? this : null,
                out _channelKey);
        }

        private void OnDisable()
        {
            if (_service != null && _handle >= 0)
                _service.Unregister(_channelKey, _handle, dynamicTransform ? this : null);
            _handle = -1;
            _service = null;
        }

        public void SyncTransform()
        {
            if (_service == null || _handle < 0) return;
            Vector3 current = WorldCenter;
            if ((current - _lastWorldPos).sqrMagnitude < 1e-6f) return;
            _lastWorldPos = current;
            _service.UpdateEmitterTransform(_channelKey, _handle, current, Vector3.Scale(boxSize, AbsVector(transform.lossyScale)));
        }

        public void Configure(ParticlePreset targetPreset, Vector3 offset, Vector3 size, float rate, int maxAlive)
        {
            preset = targetPreset;
            boxOffset = offset;
            boxSize = size;
            emissionRate = Mathf.Max(0f, rate);
            maxParticles = Mathf.Max(1, maxAlive);
        }

        private static Vector3 AbsVector(Vector3 v) => new(math.abs(v.x), math.abs(v.y), math.abs(v.z));

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.35f, 0.9f, 0.35f, 0.45f);
            Vector3 size = Vector3.Scale(boxSize, AbsVector(transform.lossyScale));
            Gizmos.DrawWireCube(WorldCenter, size);
        }
    }
}
