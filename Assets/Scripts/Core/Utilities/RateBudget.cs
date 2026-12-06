using Unity.Mathematics;

namespace TheRavine.EntityControl
{
    public struct RateBudget
    {
        private double readyTime;

        public bool TryConsume(double now, float rate, float burst) => TryConsume(now, rate, burst, 1f);

        public bool TryConsume(double now, float rate, float burst, float cost)
        {
            if (!(rate > 0f) || !(burst > 0f) || !(cost >= 1f)) return false;

            double ready = math.max(readyTime, now);
            if (ready - now + (cost - 1.0) / rate > burst / rate) return false;

            readyTime = ready + cost / rate;
            return true;
        }
    }
}
