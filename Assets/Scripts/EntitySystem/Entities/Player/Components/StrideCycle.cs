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
        private float stepCooldown;
        private float peakHeight;
        private bool wasGrounded;
        private bool started;

        public float LandingHeight { get; private set; }

        public StrideEvent Advance(float distance, bool grounded, float dt, float stride, float minAirTime,
            float minStepInterval = 0f, float footHeight = 0f)
        {
            if (!math.isfinite(footHeight)) footHeight = peakHeight;
            float elapsed = math.isfinite(dt) && dt > 0f ? dt : 0f;
            stepCooldown = math.max(0f, stepCooldown - elapsed);

            if (!started)
            {
                started = true;
                wasGrounded = grounded;
                peakHeight = footHeight;
                return StrideEvent.None;
            }

            if (!grounded)
            {
                wasGrounded = false;
                travelled = 0f;
                airTime += elapsed;
                peakHeight = math.max(peakHeight, footHeight);
                return StrideEvent.None;
            }

            if (!wasGrounded)
            {
                bool landed = airTime >= minAirTime;
                wasGrounded = true;
                airTime = 0f;
                travelled = 0f;
                LandingHeight = landed ? math.max(0f, peakHeight - footHeight) : 0f;
                peakHeight = footHeight;
                if (landed) stepCooldown = minStepInterval;
                return landed ? StrideEvent.Land : StrideEvent.None;
            }

            peakHeight = footHeight;
            if (!(stride > 0f) || !math.isfinite(distance) || distance <= 0f) return StrideEvent.None;

            travelled += math.min(distance, stride);
            if (stepCooldown > 0f)
            {
                travelled = math.min(travelled, stride);
                return StrideEvent.None;
            }
            if (travelled < stride) return StrideEvent.None;

            travelled -= stride;
            stepCooldown = minStepInterval;
            return StrideEvent.Step;
        }

        public void Reset() => this = default;
    }
}
