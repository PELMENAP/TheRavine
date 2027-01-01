namespace TheRavine.EntityControl
{
    // Saved as bits of the profile: new deeds go to the end.
    public enum Deed : byte
    {
        Hearth,
        SharedWork,
        FedTheStarving,
        Builder,
        Hunt,
        Child,
        BloodPassed,
        Winter,
        Immunity,
        Escape,
        FarTrail,
        LawMoved,
        GreyHair,
        DeepLine,
        Count,
    }

    // What the body lives through in one step.
    public struct ChronicleStep
    {
        public float Dt;
        public float HpFraction;
        public float NestDistance;
        public bool HasNest;
        public bool AtNest;
        public bool Winter;
        public bool Sick;
    }

    public struct DeedEvent : IGameEvent { public byte Deed; }

    public struct ChronicleEvent : IGameEvent
    {
        public uint Deeds;
        public int Generation;
        public int Descendants;
        public float HeirDistance;

        public readonly bool Same(in ChronicleEvent o)
            => Deeds == o.Deeds && Generation == o.Generation && Descendants == o.Descendants && HeirDistance == o.HeirDistance;
    }

    // The deeds of one line of bodies. It passes to an heir with everything in it and ends with a death that leaves no heir.
    // It is a record: nothing in the world reads it.
    public sealed class LineChronicle
    {
        public const uint AllDeeds = (1u << (int)Deed.Count) - 1u;

        private uint fresh;
        private float winterSeconds;
        private float sickSeconds;
        private bool dying;
        private bool far;

        public uint Deeds { get; private set; }
        public int Generation { get; private set; } = 1;

        public static bool Has(uint deeds, Deed deed) => (deeds & (1u << (int)deed)) != 0u;

        public void Restore(uint deeds, int generation)
        {
            Deeds = deeds & AllDeeds;
            Generation = System.Math.Max(generation, 1);
            fresh = 0u;
            ForgetBody();
        }

        public bool Note(Deed deed)
        {
            uint bit = 1u << (int)deed;
            if ((Deeds & bit) != 0u) return false;
            Deeds |= bit;
            fresh |= bit;
            return true;
        }

        // A deed recorded since the last call, one at a time.
        public bool TryTakeFresh(out Deed deed)
        {
            for (int i = 0; i < (int)Deed.Count; i++)
            {
                uint bit = 1u << i;
                if ((fresh & bit) == 0u) continue;
                fresh &= ~bit;
                deed = (Deed)i;
                return true;
            }
            deed = Deed.Count;
            return false;
        }

        public void Pass(bool ofAge, SimulationRules rules)
        {
            Generation++;
            Note(Deed.BloodPassed);
            if (ofAge) Note(Deed.GreyHair);
            if (Generation >= rules.ChronicleDeepGenerations) Note(Deed.DeepLine);
            ForgetBody();
        }

        public void End() => Restore(0u, 1);

        public void Step(in ChronicleStep step, SimulationRules rules)
        {
            if (step.HasNest) Note(Deed.Hearth);

            if (step.Winter) winterSeconds += step.Dt;
            else
            {
                if (winterSeconds > 0f && winterSeconds >= rules.ChronicleWinterSeconds) Note(Deed.Winter);
                winterSeconds = 0f;
            }

            if (step.Sick) sickSeconds += step.Dt;
            else
            {
                if (sickSeconds > 0f && sickSeconds >= rules.ChronicleSickSeconds) Note(Deed.Immunity);
                sickSeconds = 0f;
            }

            if (step.HpFraction <= rules.ChronicleDyingFraction) dying = step.HpFraction > 0f;
            else if (dying && step.HpFraction >= rules.ChronicleRecoveredFraction)
            {
                dying = false;
                Note(Deed.Escape);
            }

            if (!step.HasNest) far = false;
            else if (step.NestDistance >= rules.ChronicleTrailDistance) far = true;
            else if (far && step.AtNest)
            {
                far = false;
                Note(Deed.FarTrail);
            }
        }

        private void ForgetBody()
        {
            winterSeconds = 0f;
            sickSeconds = 0f;
            dying = false;
            far = false;
        }
    }
}
