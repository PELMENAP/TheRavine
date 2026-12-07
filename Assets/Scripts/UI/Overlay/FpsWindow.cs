using Unity.Mathematics;

namespace TheRavine.Overlay
{
    public struct FpsWindow
    {
        private double elapsed;
        private int frames;
        private float worst;

        public float Fps { get; private set; }
        public float WorstMs { get; private set; }
        public bool HasValue { get; private set; }

        public bool Add(float delta, float windowSeconds)
        {
            if (!math.isfinite(delta) || delta <= 0f) return false;

            elapsed += delta;
            frames++;
            if (delta > worst) worst = delta;
            if (elapsed < math.max(windowSeconds, 0.05f)) return false;

            Fps = (float)(frames / elapsed);
            WorstMs = worst * 1000f;
            HasValue = true;
            elapsed = 0d;
            frames = 0;
            worst = 0f;
            return true;
        }

        public void Reset() => this = default;
    }
}
