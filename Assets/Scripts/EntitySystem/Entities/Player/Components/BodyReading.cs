namespace TheRavine.EntityControl
{
    public enum BodyReadStatus : byte
    {
        Ok,
        NotReady,
        RemoteOwner,
        Dead
    }

    public sealed class BodyReading
    {
        public BodyReadStatus Status = BodyReadStatus.NotReady;
        public readonly Reason[] Rows = new Reason[CreatureReasons.Capacity];
        public int Count;
        public float Health;
        public float Energy;
        public float Stress;
        public float Warmth;
        public float AgeFraction;
        public float SpeedMul;
        public int ColonyId = ColonyPhenotype.NoColony;
        public float NestDepth;
        public byte CourtResult = CourtGate.NoReply;
        public byte CourtOutcome = BirthOutcome.None;
    }
}
