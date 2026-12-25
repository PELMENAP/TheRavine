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
}
