using UnityEngine;

namespace TheRavine.SFX.Audio
{
    public sealed class FootstepClusterField
    {
        public const int MaxBuckets = 32;

        private readonly int sectors;
        private readonly int rings;
        private readonly int buckets;
        private readonly float ringWidth;
        private readonly float window;
        private readonly float gain;
        private readonly float ceiling;
        private readonly float attack;
        private readonly float release;
        private readonly int maxHits;

        private readonly float[] weight = new float[MaxBuckets];
        private readonly Vector3[] sum = new Vector3[MaxBuckets];
        private readonly int[] hits = new int[MaxBuckets];
        private readonly float[] target = new float[MaxBuckets];
        private readonly float[] level = new float[MaxBuckets];
        private readonly Vector3[] centroid = new Vector3[MaxBuckets];
        private float timer;

        public FootstepClusterField(int sectors, int rings, float maxRadius, float window, float gain, float ceiling,
            float attack, float release, int maxHits)
        {
            this.sectors = Mathf.Clamp(sectors, 1, MaxBuckets);
            this.rings = Mathf.Clamp(rings, 1, MaxBuckets / this.sectors);
            buckets = this.sectors * this.rings;
            ringWidth = Mathf.Max(0.01f, maxRadius) / this.rings;
            this.window = Mathf.Max(0.02f, window);
            this.gain = Mathf.Max(0f, gain);
            this.ceiling = Mathf.Clamp01(ceiling);
            this.attack = Mathf.Max(0.001f, attack);
            this.release = Mathf.Max(0.001f, release);
            this.maxHits = Mathf.Max(1, maxHits);
        }

        public int BucketCount => buckets;

        public float LevelOf(int bucket) => level[bucket];
        public float TargetOf(int bucket) => target[bucket];
        public Vector3 CentroidOf(int bucket) => centroid[bucket];

        public int BucketOf(Vector3 listener, Vector3 position)
        {
            float dx = position.x - listener.x;
            float dz = position.z - listener.z;
            int ring = Mathf.Min(rings - 1, (int)(Mathf.Sqrt(dx * dx + dz * dz) / ringWidth));
            float turn = (Mathf.Atan2(dx, dz) + Mathf.PI) * (0.5f / Mathf.PI);
            int sector = Mathf.Clamp((int)(turn * sectors), 0, sectors - 1);
            return ring * sectors + sector;
        }

        public bool Add(Vector3 listener, Vector3 position, float amount)
        {
            if (!(amount > 0f)) return false;
            int b = BucketOf(listener, position);
            if (hits[b] >= maxHits) return false;
            hits[b]++;
            weight[b] += amount;
            sum[b] += position * amount;
            return true;
        }

        public void Advance(float dt)
        {
            if (dt <= 0f) return;

            timer += dt;
            if (timer >= window)
            {
                timer = 0f;
                for (int b = 0; b < buckets; b++)
                {
                    if (hits[b] > 0 && weight[b] > 0f)
                    {
                        target[b] = Mathf.Min(ceiling, gain * Mathf.Log(1f + weight[b]));
                        centroid[b] = sum[b] / weight[b];
                    }
                    else
                    {
                        target[b] = 0f;
                    }
                    hits[b] = 0;
                    weight[b] = 0f;
                    sum[b] = Vector3.zero;
                }
            }

            for (int b = 0; b < buckets; b++)
            {
                float tau = target[b] > level[b] ? attack : release;
                level[b] += (target[b] - level[b]) * (1f - Mathf.Exp(-dt / tau));
                if (target[b] <= 0f && level[b] < 0.005f) level[b] = 0f;
            }
        }

        public void Clear()
        {
            System.Array.Clear(weight, 0, MaxBuckets);
            System.Array.Clear(sum, 0, MaxBuckets);
            System.Array.Clear(hits, 0, MaxBuckets);
            System.Array.Clear(target, 0, MaxBuckets);
            System.Array.Clear(level, 0, MaxBuckets);
            System.Array.Clear(centroid, 0, MaxBuckets);
            timer = 0f;
        }
    }
}
