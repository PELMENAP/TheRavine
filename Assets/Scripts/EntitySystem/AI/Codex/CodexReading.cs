using System;
using System.IO;

namespace TheRavine.EntitySystem.AI.Codex
{
    // The public codex and the owner's eligible lobby counterparty. No stakes, purses, history or estimator internals.
    public sealed class CodexReading
    {
        public const int Axes = (int)VarianceAxis.Count;
        private const int MaxRecords = 256;
        private const int MaxBytes = 1024 + MaxRecords * (12 + Axes * 4);
        private const byte Version = 1;

        public LawRecord[] Laws;
        public readonly float[] Theta = new float[Axes], Effective = new float[Axes], External = new float[Axes],
            Opposition = new float[Axes], Prices = new float[Axes], Minimum = new float[Axes], Maximum = new float[Axes];
        public int Samples, Capacity, MaxAxes, ColonyAuthor;
        public bool Prior, Economy;
        public float Inertia, Decay, Prune, Limit, Budget, Proposal, MinimumInvestment;

        public static CodexReading Read(WorldCodexService service, SimulationRules rules, int colonyAuthor)
        {
            var view = new CodexReading
            {
                Laws = service.Laws.ToArray(), Samples = service.PriceSamples, Prior = service.PricesFromPrior,
                Capacity = rules.CodexMaxLaws, MaxAxes = rules.CodexMaxAxesPerLaw, Limit = rules.CodexMaxDeltaPerAxis,
                Budget = rules.CodexFreeBudget, Proposal = rules.CodexProposeCost, MinimumInvestment = rules.CodexMinInvest,
                Inertia = rules.CodexInertia, Decay = rules.CodexSupportDecay, Prune = rules.CodexPruneSupport,
                Economy = rules.EconomyEnabled, ColonyAuthor = colonyAuthor
            };
            service.Theta.CopyTo(view.Theta);
            service.Opposition.CopyTo(view.Opposition);
            service.Prices.CopyTo(view.Prices);
            rules.CodexAxisMin.CopyTo(view.Minimum);
            rules.CodexAxisMax.CopyTo(view.Maximum);
            for (int k = 0; k < Axes; k++)
            {
                view.Effective[k] = service.EffectiveMultiplier(k);
                view.External[k] = service.AppliedPerturbation(k);
            }
            Array.Sort(view.Laws, static (a, b) => a.Id.CompareTo(b.Id));
            return view;
        }

        public int IndexOf(int id)
        {
            int lo = 0, hi = Laws.Length - 1;
            while (lo <= hi)
            {
                int i = (lo + hi) / 2;
                if (Laws[i].Id == id) return i;
                if (Laws[i].Id < id) lo = i + 1;
                else hi = i - 1;
            }
            return -1;
        }

        public byte[] Encode()
        {
            using var stream = new MemoryStream(1024 + Laws.Length * (12 + 4 * Axes));
            using var writer = new BinaryWriter(stream);
            writer.Write(Version);
            writer.Write((byte)Axes);
            writer.Write(Samples);
            writer.Write(Prior);
            writer.Write(Economy);
            writer.Write(ColonyAuthor);
            writer.Write(Capacity);
            writer.Write(MaxAxes);
            writer.Write(Inertia);
            writer.Write(Decay);
            writer.Write(Prune);
            writer.Write(Limit);
            writer.Write(Budget);
            writer.Write(Proposal);
            writer.Write(MinimumInvestment);
            for (int k = 0; k < Axes; k++)
            {
                writer.Write(Theta[k]);
                writer.Write(Effective[k]);
                writer.Write(External[k]);
                writer.Write(Opposition[k]);
                writer.Write(Prices[k]);
                writer.Write(Minimum[k]);
                writer.Write(Maximum[k]);
            }
            writer.Write(Laws.Length);
            foreach (ref readonly var law in Laws.AsSpan())
            {
                writer.Write(law.Id);
                writer.Write(law.Author);
                writer.Write(law.Support);
                foreach (float d in LawRecord.DeltaReadOnly(in law)[..Axes]) writer.Write(d);
            }
            return stream.ToArray();
        }

        public static CodexReading Decode(byte[] data)
        {
            if (data == null || data.Length > MaxBytes) return null;
            using var stream = new MemoryStream(data, false);
            using var reader = new BinaryReader(stream);
            try
            {
                if (reader.ReadByte() != Version || reader.ReadByte() != Axes) return null;
                var view = new CodexReading
                {
                    Samples = reader.ReadInt32(), Prior = reader.ReadBoolean(), Economy = reader.ReadBoolean(),
                    ColonyAuthor = reader.ReadInt32(), Capacity = reader.ReadInt32(), MaxAxes = reader.ReadInt32(),
                    Inertia = Number(), Decay = Number(), Prune = Number(), Limit = Number(),
                    Budget = Number(), Proposal = Number(), MinimumInvestment = Number()
                };
                if (view.Samples < 0 || view.Capacity is < 1 or > MaxRecords || view.MaxAxes is < 1 or > Axes ||
                    view.Inertia <= 0 || view.Decay <= 0 || view.Prune < 0 || view.Limit <= 0 || view.Proposal < 0 ||
                    view.MinimumInvestment <= 0 || view.ColonyAuthor != 0 && !CodexAuthor.IsColony(view.ColonyAuthor)) return null;
                for (int k = 0; k < Axes; k++)
                {
                    view.Theta[k] = Number();
                    view.Effective[k] = Number();
                    view.External[k] = Number();
                    view.Opposition[k] = Number();
                    view.Prices[k] = Number();
                    view.Minimum[k] = Number();
                    view.Maximum[k] = Number();
                    if (view.Minimum[k] > 0 || view.Maximum[k] < 0 || view.Effective[k] < 0 || view.Opposition[k] < 0) return null;
                }
                int count = reader.ReadInt32();
                if (count < 0 || count > view.Capacity || stream.Length - stream.Position != count * (12 + 4 * Axes)) return null;
                view.Laws = new LawRecord[count];
                int last = 0;
                foreach (ref var law in view.Laws.AsSpan())
                {
                    law.Id = reader.ReadInt32();
                    law.Author = reader.ReadInt32();
                    law.Support = Number();
                    if (law.Id <= last || law.Author == CodexAuthor.None || law.Support < 0) return null;
                    last = law.Id;
                    law.Alive = 1;
                    var delta = LawRecord.Delta(ref law);
                    for (int k = 0; k < Axes; k++) delta[k] = Number();
                }
                return view;
            }
            catch (IOException) { return null; }

            float Number()
            {
                float value = reader.ReadSingle();
                if (!float.IsFinite(value)) throw new IOException();
                return value;
            }
        }
    }
}
