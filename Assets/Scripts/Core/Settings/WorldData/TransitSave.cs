using System;

namespace TheRavine.Base
{
    // A stop in the saved transit contract, ordered along the closed loop.
    public partial class TransitStopSave
    {
        public int colonyId;
        public float x;
        public float y;
        public float z;
        public int loopOrder;

        public TransitStopSave Clone() => (TransitStopSave)MemberwiseClone();
    }

    // A carriage state stored inside the transit contract.
    public partial class TransitCarriageSave
    {
        public int id;
        public float arcDistance;
        public float dwellLeft;
        public sbyte direction;
        public int passengerCount;
        public int cargoCount;

        public TransitCarriageSave Clone() => (TransitCarriageSave)MemberwiseClone();
    }

    // Initial transit contract forged across colony stops before the cycle begins (editable later via WorldCodexService).
    public partial class TransitSave
    {
        public const int CurrentVersion = 1;

        public int version;
        public bool seeded;
        public TransitStopSave[] stops;
        public TransitCarriageSave[] carriages;
        public int nextId;

        public TransitSave Clone()
        {
            var copy = new TransitSave
            {
                version = version,
                seeded = seeded,
                nextId = nextId,
                stops = CloneStops(stops),
                carriages = CloneCarriages(carriages),
            };
            return copy;
        }

        private static TransitStopSave[] CloneStops(TransitStopSave[] source)
        {
            if (source == null) return null;
            var copy = new TransitStopSave[source.Length];
            for (int i = 0; i < source.Length; i++) copy[i] = source[i]?.Clone();
            return copy;
        }

        private static TransitCarriageSave[] CloneCarriages(TransitCarriageSave[] source)
        {
            if (source == null) return null;
            var copy = new TransitCarriageSave[source.Length];
            for (int i = 0; i < source.Length; i++) copy[i] = source[i]?.Clone();
            return copy;
        }
    }
}
