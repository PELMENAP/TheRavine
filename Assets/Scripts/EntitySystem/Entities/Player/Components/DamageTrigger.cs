using Unity.Mathematics;

namespace TheRavine.EntityControl
{
    public struct DamageTrigger
    {
        private float baseline;
        private double nextAllowed;
        private bool primed;

        public bool Observe(float health, double now, float epsilon, float cooldown)
        {
            if (!math.isfinite(health)) return false;

            if (!primed)
            {
                primed = true;
                baseline = health;
                return false;
            }

            if (health >= baseline)
            {
                baseline = health;
                return false;
            }

            if (baseline - health <= epsilon) return false;

            baseline = health;
            if (now < nextAllowed) return false;

            nextAllowed = now + math.max(cooldown, 0f);
            return true;
        }

        public void Reset() => this = default;
    }
}
