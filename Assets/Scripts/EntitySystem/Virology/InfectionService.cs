using System;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.Base;

namespace TheRavine.EntityControl.Virology
{
    public sealed class InfectionService : IDisposable
    {
        public const int MaxNeighbors = 16;
        public const int PayloadCapacity = 96;
        private ushort[] _payload;
        private ushort[] _mutated;
        private XorShift32 _rng;
        private bool _created;

        public int Transmissions { get; private set; }
        public int Recombinations { get; private set; }
        public int SuperinfectionBlocks { get; private set; }
        public int FailedAttempts { get; private set; }

        public InfectionService(uint seed)
        {
            _payload = new ushort[PayloadCapacity];
            _mutated = new ushort[PayloadCapacity];
            _rng = new XorShift32(seed == 0u ? 0x1234567u : seed);
            _created = true;
        }

        public void ProcessSpread(EntityModel[] batch, int start, int end)
        {
            if (!_created || batch == null) return;
            if (start < 0) start = 0;
            if (end > batch.Length) end = batch.Length;

            for (int i = start; i < end; i++)
            {
                var donor = batch[i];
                if (donor == null || donor.IsDisposed || donor.IsDeathPending) continue;

                var virology = donor.Virology;
                if (virology == null || !virology.IsCreated || virology.IsDisposed) continue;
                if (!virology.Modifiers.SpreadRequested) continue;

                ref var m = ref virology.Modifiers;
                float amp    = m.SpreadAmp;
                float radius = m.SpreadViaSpeech ? SimulationRules.Frame.SpeechSpreadRadius : SimulationRules.Frame.ContactRadius;
                m.SpreadRequested = false;
                m.SpreadViaSpeech = false;
                m.SpreadAmp = 0f;

                TryTransmit(donor, virology, amp, radius);
            }
        }

        private readonly EntityModel[] _neighbors = new EntityModel[MaxNeighbors];

        private void TryTransmit(EntityModel donor, VirologyComponent virology, float amp, float radius)
        {
            int donorIndex = virology.SegmentIndexAt(virology.LastCodonIndex);
            if (donorIndex < 0) { FailedAttempts++; return; }

            int found = donor.Perception.FindEntitiesInRadius(donor.Motor.Position(), donor, radius, _neighbors);
            if (found == 0) { FailedAttempts++; return; }

            var target = SelectTarget(donor, found, amp);
            Array.Clear(_neighbors, 0, found);
            if (target == null) { FailedAttempts++; return; }

            float hostViability = donor.Stats != null && !donor.Stats.IsDisposed && donor.Stats.MaxHealth > 0f
                ? math.saturate(donor.Stats.Hp / donor.Stats.MaxHealth)
                : 0f;

            ref readonly var rules = ref SimulationRules.Frame;
            float entropyMul = WorldEntropy.Lerp(0.2f, 2f, WorldEntropy.Current);
            float chance = math.saturate(amp * rules.InfectionAccuracyBias * entropyMul) * math.max(hostViability, rules.InfectionSelectionFloor);
            if (ViralMutator.NextUnit(ref _rng) > chance) { FailedAttempts++; return; }

            if (!Deliver(virology, donorIndex, target.Virology)) return;
            CarryPoi(donor, virology, target);
            ShareMaps(donor, virology, target);
        }

        public bool TryTransmitBite(EntityModel attacker, EntityModel target)
            => TryTransmitBite(attacker?.Virology, target);

        public bool TryTransmitBite(VirologyComponent virology, EntityModel target)
            => Resolve(target) != null && TryTransmitBite(virology, target.Virology);

        public bool TryTransmitBite(EntityModel attacker, VirologyComponent target) => TryTransmitBite(attacker?.Virology, target);

        public bool TryTransmitBite(VirologyComponent virology, VirologyComponent target)
        {
            if (!_created || target == null || !target.IsCreated || target.IsDisposed) return false;
            if (virology == null || !virology.IsCreated || virology.IsDisposed) return false;
            ref readonly var r = ref SimulationRules.Frame;
            float chance = r.BiteTransmissionChance * (1f + virology.Modifiers.BiteSeek * r.BiteSeekTransmitMul);
            if (ViralMutator.NextUnit(ref _rng) >= chance) return false;

            int index = virology.RandomViralSegment();
            if (index < 0) return false;
            return Deliver(virology, index, target);
        }

        public bool TryTransmitContact(EntityModel donor, EntityModel receiver, float chance)
        {
            if (!_created || Resolve(receiver) == null) return false;
            var virology = donor?.Virology;
            if (virology == null || !virology.IsCreated || virology.IsDisposed) return false;
            if (ViralMutator.NextUnit(ref _rng) >= chance) return false;

            int index = virology.RandomViralSegment();
            if (index < 0) return false;
            return Deliver(virology, index, receiver.Virology);
        }

        public bool TryTransmitGift(EntityModel donor, EntityModel receiver)
        {
            if (!_created || Resolve(receiver) == null) return false;
            var virology = donor?.Virology;
            if (virology == null || !virology.IsCreated || virology.IsDisposed) return false;

            float gift = virology.Modifiers.GiftSpread;
            if (gift < SimulationRules.Frame.GiftSpreadThreshold || ViralMutator.NextUnit(ref _rng) >= gift) return false;

            int index = virology.RandomViralSegment();
            if (index < 0) return false;
            if (!Deliver(virology, index, receiver.Virology)) return false;
            ShareMaps(donor, virology, receiver);
            return true;
        }

        public bool InfectFromPayload(EntityModel receiver, in ViralPayload payload)
        {
            return Resolve(receiver) != null && InfectFromPayload(receiver.Virology, in payload);
        }

        public bool InfectFromPayload(VirologyComponent receiver, in ViralPayload payload)
        {
            if (!_created || receiver == null || !receiver.IsCreated || receiver.IsDisposed || payload.Codons == null || payload.Count <= 0) return false;

            int count = math.min(payload.Count, PayloadCapacity);
            Array.Copy(payload.Codons, _payload, count);

            int mutated = ViralMutator.Transmit(_payload, 0, count, _mutated, SimulationRules.Frame.BaseMutationRate, ref _rng);
            if (mutated <= 0) return false;

            return Insert(receiver, mutated, payload.LineageId);
        }

        private bool Deliver(VirologyComponent virology, int donorIndex, VirologyComponent target)
        {
            int count = virology.Restrict(donorIndex, _payload);
            if (count <= 0) { FailedAttempts++; return false; }

            float rate = ViralMutator.ResolveRate(virology.FirstCodonOf(donorIndex),
                virology.Centroids, VirologyRuntime.CellBias, virology.Sharpness,
                virology.Modifiers.MutationRateDelta);

            int mutatedCount = ViralMutator.Transmit(_payload, 0, count, _mutated, rate, ref _rng);
            if (mutatedCount <= 0) { FailedAttempts++; return false; }

            return Insert(target, mutatedCount, virology.LineageOf(donorIndex));
        }

        private bool Insert(VirologyComponent receiver, int mutatedCount, ulong lineageId)
        {
            ulong strainId = ViralMutator.ComputeStrainId(_mutated, mutatedCount);

            if (receiver.HasStrain(strainId, out int existing))
            {
                receiver.ReinforceSegment(existing, SimulationRules.Frame.SuperinfectionBoost);
                SuperinfectionBlocks++;
                return false;
            }

            ulong signature = Segment.ComputeSignature(_mutated, 0, mutatedCount);

            if (receiver.TryFindLineageMatch(signature, strainId, out int partner)
                && ViralMutator.NextUnit(ref _rng) < SimulationRules.Frame.RecombinationChance)
            {
                bool ok = Recombine(receiver, partner, mutatedCount);
                if (ok) Recombinations++;
                else FailedAttempts++;
                return ok;
            }

            if (receiver.TryInsertSegment(_mutated, mutatedCount, strainId, lineageId, _rng.NextUInt()))
            {
                Transmissions++;
                return true;
            }
            FailedAttempts++;
            return false;
        }

        private static void CarryPoi(EntityModel donor, VirologyComponent virology, EntityModel target)
        {
            if (virology.Modifiers.CarryPoi < SimulationRules.Frame.CarryPoiThreshold) return;

            float2 here = donor.Position2D;
            if (!donor.Points.TryGetNearest(in here, out float2 poi)) return;
            target.Points.TryRemember(in poi, SimulationRules.Active.RememberPointMinSpacing);
            target.Colony?.Pois.Offer(poi, 0f, 0f);
        }

        private static void ShareMaps(EntityModel donor, VirologyComponent virology, EntityModel target)
        {
            if (virology.Modifiers.MapShare < SimulationRules.Frame.MapShareThreshold) return;

            var from = donor.Colony;
            var to   = target.Colony;
            if (from == null || to == null || ReferenceEquals(from, to)) return;

            from.Pois.CopyTo(to.Pois);
            if (from.Nest.HasFoodPeak)
                to.Nest.Mark(ColonyChannel.Food, from.Nest.FoodPeak, SimulationRules.Frame.NestFoodMark);
        }

        private static EntityModel Resolve(EntityModel model)
        {
            if (model == null || model.IsDisposed || model.IsDeathPending) return null;
            var v = model.Virology;
            return v != null && v.IsCreated && !v.IsDisposed ? model : null;
        }

        private bool Recombine(VirologyComponent receiver, int partner, int incomingCount)
        {
            int residentCount = receiver.CopySegment(partner, _payload);
            if (residentCount <= 0) return false;

            int cutIncoming = 1 + (int)(_rng.NextUInt() % (uint)math.max(1, incomingCount - 1));
            int cutResident = 1 + (int)(_rng.NextUInt() % (uint)math.max(1, residentCount - 1));

            int tail = math.min(residentCount - cutResident, PayloadCapacity - cutIncoming);
            if (tail <= 0) return false;

            for (int i = 0; i < tail; i++)
                _mutated[cutIncoming + i] = _payload[cutResident + i];

            int total = cutIncoming + tail;

            ulong hybridStrain  = ViralMutator.ComputeStrainId(_mutated, total);
            ulong hybridLineage = receiver.LineageOf(partner);

            return receiver.TryInsertSegment(_mutated, total, hybridStrain, hybridLineage, _rng.NextUInt());
        }

        public bool InjectStrain(EntityModel target, int length, uint seed) => InjectStrain(target?.Virology, length, seed);

        public bool InjectStrain(VirologyComponent target, int length, uint seed)
        {
            if (!_created || target == null || !target.IsCreated || target.IsDisposed) return false;

            length = math.clamp(length, 4, PayloadCapacity);
            var rng = new XorShift32(seed == 0u ? 1u : seed);
            for (int i = 0; i < length; i++)
                _mutated[i] = (ushort)(rng.NextUInt() & 0xFFFFu);

            ulong strainId = ViralMutator.ComputeStrainId(_mutated, length);
            return target.TryInsertSegment(_mutated, length, strainId, strainId, rng.NextUInt());
        }

        public bool InjectRecipe(EntityModel target, ProteinAction[] recipe, uint seed)
        {
            if (!_created || recipe == null || recipe.Length == 0) return false;

            var virology = target?.Virology;
            if (virology == null || !virology.IsCreated || virology.IsDisposed) return false;

            int count = StrainComposer.Compose(recipe, _mutated, seed);
            if (count <= 0) return false;

            ulong strainId = ViralMutator.ComputeStrainId(_mutated, count);
            return virology.TryInsertSegment(_mutated, count, strainId, strainId, seed ^ 0xA5A5A5A5u);
        }

        private EntityModel SelectTarget(EntityModel donor, int found, float amp)
        {
            if (amp >= SimulationRules.Frame.InfectionTargetedAmp)
            {
                EntityModel best = null;
                float minD = float.MaxValue;
                Vector3 origin = donor.Motor.Position();

                for (int i = 0; i < found; i++)
                {
                    var candidate = Resolve(_neighbors[i]);
                    if (candidate == null) continue;
                    float d = (candidate.Motor.Position() - origin).sqrMagnitude;
                    if (d >= minD) continue;
                    minD = d;
                    best = candidate;
                }
                return best;
            }

            int pick = (int)(_rng.NextUInt() % (uint)found);
            return Resolve(_neighbors[pick]);
        }

        public void Dispose()
        {
            if (!_created) return;
            _created = false;
        }
    }
}
