using Unity.Mathematics;

namespace TheRavine.EntityControl
{
    public enum CreatureAct : byte
    {
        None,
        Place,
        PickUp,
        Court,
        Deposit,
        Mark,
        Blueprint,
        Build,
        Rest,
        Eat,
        Fight,
        Craft,
    }

    public struct CreatureDecision
    {
        public float2 Move;
        public bool Sprint;
        public float2 Aim;
        public CreatureAct Act;
        public long Target;
        public int ObjectId;
        public byte Level;
        public byte Kind;
        // Seconds a blow was held.
        public float Held;
        // What goes into a craft; the surroundings chosen for it are in Kind.
        public CraftMix Mix;
    }

    public struct CreatureSenses
    {
        public float3 Position;
        public float HpFraction;
        public float EnergyFraction;
        public double Time;
    }
}
