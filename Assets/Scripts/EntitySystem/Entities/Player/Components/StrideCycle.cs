using Unity.Mathematics;

namespace TheRavine.EntityControl
{
    public enum StrideEvent : byte
    {
        None = 0,
        Step = 1,
        Land = 2
    }

    public struct StrideCycle
    {
        private float travelled;
        private float airTime;
        private bool wasGrounded;
        private bool started;

        public StrideEvent Advance(float distance, bool grounded, float dt, float stride, float minAirTime)
        {
            if (!started)
            {
                started = true;
                wasGrounded = grounded;
                travelled = 0f;
                airTime = 0f;
                return StrideEvent.None;
            }

            if (!grounded)
            {
                wasGrounded = false;
                travelled = 0f;
                if (math.isfinite(dt) && dt > 0f) airTime += dt;
                return StrideEvent.None;
            }

            if (!wasGrounded)
            {
                bool landed = airTime >= minAirTime;
                wasGrounded = true;
                airTime = 0f;
                travelled = 0f;
                return landed ? StrideEvent.Land : StrideEvent.None;
            }

            if (!(stride > 0f) || !math.isfinite(distance) || distance <= 0f) return StrideEvent.None;

            travelled += math.min(distance, stride);
            if (travelled < stride) return StrideEvent.None;

            travelled -= stride;
            return StrideEvent.Step;
        }

        public void Reset() => this = default;
    }
}
