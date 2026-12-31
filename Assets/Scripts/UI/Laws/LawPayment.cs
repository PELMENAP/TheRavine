using System;

namespace TheRavine.UI.Laws
{
    // One review captures intent, never a row number or a mutable draft.
    public sealed class LawPayment
    {
        public readonly LobbyAction Action;
        public readonly int Target, Payer, Colony;
        public readonly float Energy;
        public readonly long Offer;
        public readonly float[] Delta;
        private bool consumed;

        public LawPayment(LobbyAction action, int target, int payer, int colony, float energy, long offer, float[] delta)
        {
            Action = action;
            Target = target;
            Payer = payer;
            Colony = colony;
            Energy = energy;
            Offer = offer;
            Delta = delta == null ? null : (float[])delta.Clone();
        }

        public bool Take(LobbyAction action, int target, int payer, int colony, float energy, long offer, float[] delta)
        {
            if (consumed) return false;
            consumed = true;
            return Action == action && Target == target && Payer == payer && Colony == colony && Energy == energy
                && Offer == offer && Delta.AsSpan().SequenceEqual(delta);
        }
    }
}
