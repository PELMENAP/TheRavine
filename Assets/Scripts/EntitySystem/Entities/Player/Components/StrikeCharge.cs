using UnityEngine;

namespace TheRavine.EntityControl
{
    // The blow the local player holds now, for the view.
    public readonly struct StrikeCharge
    {
        public readonly ChargeCurve Curve;
        public readonly float Held;

        public StrikeCharge(in ChargeCurve curve, float held)
        {
            Curve = curve;
            Held = held;
        }
    }

    // The jump the local player holds now, for the view.
    public readonly struct JumpCharge
    {
        public readonly AnimationCurve Curve;
        public readonly float Seconds;
        public readonly float Held;

        public JumpCharge(AnimationCurve curve, float seconds, float held)
        {
            Curve = curve;
            Seconds = seconds;
            Held = held;
        }
    }
}
