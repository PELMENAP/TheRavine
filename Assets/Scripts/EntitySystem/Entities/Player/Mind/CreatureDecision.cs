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
    }

    public struct CreatureSenses
    {
        public float3 Position;
        public float HpFraction;
        public float EnergyFraction;
        public double Time;
    }
}
