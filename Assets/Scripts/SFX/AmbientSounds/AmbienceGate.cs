using UnityEngine;

namespace TheRavine.SFX.AmbientSounds
{
    public struct AmbienceGate
    {
        public float Level;
        public float Target;
        public bool On;

        public bool Active => On || Level > 0f;

        public void Evaluate(float value, float onThreshold, float offThreshold)
        {
            float off = Mathf.Min(offThreshold, onThreshold);
            if (On)
            {
                if (value < off) On = false;
            }
            else if (value > onThreshold)
            {
                On = true;
            }
            Target = On ? value : 0f;
        }

        public void Advance(float dt, float attack, float release)
        {
            if (dt <= 0f) return;
            float tau = Mathf.Max(0.001f, Target > Level ? attack : release);
            Level += (Target - Level) * (1f - Mathf.Exp(-dt / tau));
            if (!On && Level < 0.005f) Level = 0f;
        }

        public void Reset()
        {
            Level = 0f;
            Target = 0f;
            On = false;
        }
    }
}
