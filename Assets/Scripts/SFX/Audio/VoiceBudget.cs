using System;

namespace TheRavine.SFX.Audio
{
    public enum VoiceCategory : byte { Auto, Ui, World, Cluster, Ambience, Music, Speech }

    public enum VoiceProtection : byte { None, Protected, Critical }

    public enum VoiceVerdict : byte { Reject, Admit, Displace }

    [Serializable]
    public struct VoiceCategoryRule
    {
        public VoiceCategory Category;
        public int Reserved;
        public int Max;
        public int CriticalSlots;
        public float BaseScore;

        public VoiceCategoryRule(VoiceCategory category, int reserved, int max, int criticalSlots, float baseScore)
        {
            Category = category;
            Reserved = reserved;
            Max = max;
            CriticalSlots = criticalSlots;
            BaseScore = baseScore;
        }
    }

    public readonly struct VoiceTicket
    {
        public readonly int Slot;
        public readonly int Generation;

        public VoiceTicket(int slot, int generation)
        {
            Slot = slot;
            Generation = generation;
        }

        public bool IsValid => Generation != 0;
    }

    public sealed class VoiceBudget
    {
        public const int MaxSlots = 64;
        public const int CategoryCount = 7;
        public const float ScoreMin = 0f;
        public const float ScoreMax = 1f;
        public const int UnityPriorityBest = 0;
        public const int UnityPriorityWorst = 255;

        private readonly bool[] active = new bool[MaxSlots];
        private readonly byte[] category = new byte[MaxSlots];
        private readonly byte[] protection = new byte[MaxSlots];
        private readonly float[] score = new float[MaxSlots];
        private readonly int[] generation = new int[MaxSlots];
        private readonly int[] group = new int[MaxSlots];
        private readonly long[] sequence = new long[MaxSlots];

        private readonly int[] counts = new int[CategoryCount];
        private readonly int[] criticalCounts = new int[CategoryCount];
        private readonly int[] reserved = new int[CategoryCount];
        private readonly int[] max = new int[CategoryCount];
        private readonly int[] criticalSlots = new int[CategoryCount];
        private readonly float[] baseScore = new float[CategoryCount];

        private readonly int[] planCounts = new int[CategoryCount];
        private readonly int[] planCritical = new int[CategoryCount];
        private readonly int[] victims = new int[MaxSlots];
        private readonly int[] victimGroups = new int[MaxSlots];

        private int total;
        private int capacity;
        private int planTotal;
        private ulong planMask;
        private int victimCount;
        private long nextSequence;
        private float replaceMargin;

        public VoiceBudget(int capacity, VoiceCategoryRule[] rules, float replaceMargin = 0.05f)
        {
            Configure(capacity, rules, replaceMargin);
        }

        public int Capacity => capacity;
        public int Total => total;
        public int Free => capacity - total;
        public float ReplaceMargin => replaceMargin;
        public int VictimCount => victimCount;

        public static int CapacityFor(int realVoices, int headroom)
        {
            int value = realVoices - Math.Max(0, headroom);
            if (value < 1) value = 1;
            return value > MaxSlots ? MaxSlots : value;
        }

        public static float ClampScore(float value)
        {
            if (!(value > ScoreMin)) return ScoreMin;
            return value > ScoreMax ? ScoreMax : value;
        }

        public static int ToUnityPriority(float value)
        {
            int p = UnityPriorityWorst - (int)Math.Round(ClampScore(value) * UnityPriorityWorst);
            return p < UnityPriorityBest ? UnityPriorityBest : p;
        }

        public void Configure(int newCapacity, VoiceCategoryRule[] rules, float margin)
        {
            capacity = newCapacity < 1 ? 1 : newCapacity > MaxSlots ? MaxSlots : newCapacity;
            replaceMargin = margin < 0f ? 0f : margin;

            for (int i = 1; i < CategoryCount; i++)
            {
                reserved[i] = 0;
                max[i] = capacity;
                criticalSlots[i] = 0;
                baseScore[i] = 0.5f;
            }

            if (rules == null) return;
            for (int i = 0; i < rules.Length; i++)
            {
                int c = (int)rules[i].Category;
                if (c <= 0 || c >= CategoryCount) continue;
                int cap = Math.Min(Math.Max(1, rules[i].Max), capacity);
                int res = Math.Min(Math.Max(0, rules[i].Reserved), cap);
                max[c] = cap;
                reserved[c] = res;
                criticalSlots[c] = Math.Min(Math.Max(0, rules[i].CriticalSlots), res);
                baseScore[c] = ClampScore(rules[i].BaseScore);
            }
        }

        public int Count(VoiceCategory c) => counts[Index(c)];
        public int CriticalCount(VoiceCategory c) => criticalCounts[Index(c)];
        public int ReservedOf(VoiceCategory c) => reserved[Index(c)];
        public int MaxOf(VoiceCategory c) => max[Index(c)];
        public float BaseScoreOf(VoiceCategory c) => baseScore[Index(c)];

        public bool IsActive(int slot) => (uint)slot < MaxSlots && active[slot];
        public int GenerationOf(int slot) => generation[slot];
        public VoiceCategory CategoryOf(int slot) => (VoiceCategory)category[slot];
        public VoiceProtection ProtectionOf(int slot) => (VoiceProtection)protection[slot];
        public float ScoreOf(int slot) => score[slot];
        public int GroupOf(int slot) => group[slot];
        public int VictimAt(int index) => victims[index];
        public int VictimGroupAt(int index) => victimGroups[index];

        public bool IsCurrent(VoiceTicket ticket)
            => ticket.IsValid && (uint)ticket.Slot < MaxSlots && active[ticket.Slot] && generation[ticket.Slot] == ticket.Generation;

        public bool Rescore(VoiceTicket ticket, float value)
        {
            if (!IsCurrent(ticket)) return false;
            score[ticket.Slot] = ClampScore(value);
            return true;
        }

        public bool Release(VoiceTicket ticket)
        {
            if (!IsCurrent(ticket)) return false;
            ReleaseSlot(ticket.Slot);
            return true;
        }

        public void ReleaseSlot(int slot)
        {
            if ((uint)slot >= MaxSlots || !active[slot]) return;
            int c = category[slot];
            active[slot] = false;
            counts[c]--;
            if (protection[slot] == (byte)VoiceProtection.Critical) criticalCounts[c]--;
            total--;
            group[slot] = 0;
        }

        public int ReleaseGroup(int groupId)
        {
            if (groupId == 0) return 0;
            int released = 0;
            for (int s = 0; s < MaxSlots; s++)
            {
                if (!active[s] || group[s] != groupId) continue;
                ReleaseSlot(s);
                released++;
            }
            return released;
        }

        public void Clear()
        {
            for (int s = 0; s < MaxSlots; s++) active[s] = false;
            Array.Clear(counts, 0, CategoryCount);
            Array.Clear(criticalCounts, 0, CategoryCount);
            Array.Clear(group, 0, MaxSlots);
            total = 0;
            victimCount = 0;
        }

        public bool TryAcquire(VoiceCategory c, VoiceProtection p, float value, int groupId, int count, VoiceTicket[] tickets)
        {
            victimCount = 0;
            if (count < 1 || count > MaxSlots || tickets == null || tickets.Length < count) return false;

            float clamped = ClampScore(value);
            BeginPlan();
            for (int i = 0; i < count; i++)
            {
                if (Plan(c, p, clamped, out int victim) == VoiceVerdict.Reject)
                {
                    victimCount = 0;
                    return false;
                }
                if (victim >= 0) victims[victimCount++] = victim;
            }

            for (int i = 0; i < victimCount; i++)
            {
                victimGroups[i] = group[victims[i]];
                ReleaseSlot(victims[i]);
            }
            int ci = Index(c);
            for (int i = 0; i < count; i++)
            {
                int slot = FreeSlot();
                active[slot] = true;
                category[slot] = (byte)ci;
                protection[slot] = (byte)p;
                score[slot] = clamped;
                group[slot] = groupId;
                sequence[slot] = nextSequence++;
                generation[slot]++;
                if (generation[slot] == 0) generation[slot] = 1;
                counts[ci]++;
                if (p == VoiceProtection.Critical) criticalCounts[ci]++;
                total++;
                tickets[i] = new VoiceTicket(slot, generation[slot]);
            }
            return true;
        }

        public VoiceVerdict Evaluate(VoiceCategory c, VoiceProtection p, float value, out int victim)
        {
            BeginPlan();
            return Plan(c, p, ClampScore(value), out victim);
        }

        private static int Index(VoiceCategory c)
        {
            int i = (int)c;
            return i <= 0 || i >= CategoryCount ? (int)VoiceCategory.World : i;
        }

        private int FreeSlot()
        {
            for (int s = 0; s < MaxSlots; s++)
                if (!active[s]) return s;
            return 0;
        }

        private void BeginPlan()
        {
            Array.Copy(counts, planCounts, CategoryCount);
            Array.Copy(criticalCounts, planCritical, CategoryCount);
            planTotal = total;
            planMask = 0UL;
        }

        private VoiceVerdict Plan(VoiceCategory category, VoiceProtection p, float value, out int victim)
        {
            victim = -1;
            int c = Index(category);
            bool critical = p == VoiceProtection.Critical;

            int categoryLoad = planCounts[c] + (critical ? 0 : Math.Max(0, criticalSlots[c] - planCritical[c]));
            if (categoryLoad >= max[c])
            {
                int same = FindVictim(c, p, value, true, false);
                if (same < 0) return VoiceVerdict.Reject;
                Displace(same, c, critical);
                victim = same;
                return VoiceVerdict.Displace;
            }

            int unfilledOthers = 0;
            for (int k = 1; k < CategoryCount; k++)
                if (k != c) unfilledOthers += Math.Max(0, reserved[k] - planCounts[k]);

            if (planTotal + unfilledOthers < capacity)
            {
                planCounts[c]++;
                if (critical) planCritical[c]++;
                planTotal++;
                return VoiceVerdict.Admit;
            }

            int other = FindVictim(c, p, value, false, planCounts[c] < reserved[c]);
            if (other < 0) return VoiceVerdict.Reject;
            Displace(other, c, critical);
            victim = other;
            return VoiceVerdict.Displace;
        }

        private void Displace(int slot, int incomingCategory, bool incomingCritical)
        {
            int k = category[slot];
            planMask |= 1UL << slot;
            planCounts[k]--;
            if (protection[slot] == (byte)VoiceProtection.Critical) planCritical[k]--;
            planCounts[incomingCategory]++;
            if (incomingCritical) planCritical[incomingCategory]++;
        }

        private int FindVictim(int c, VoiceProtection p, float value, bool sameCategoryOnly, bool reclaiming)
        {
            int best = -1;
            for (int s = 0; s < MaxSlots; s++)
            {
                if (!active[s] || (planMask & (1UL << s)) != 0UL) continue;
                int k = category[s];
                bool sameCategory = k == c;
                if (sameCategoryOnly)
                {
                    if (!sameCategory) continue;
                }
                else if (!sameCategory && planCounts[k] <= reserved[k]) continue;

                if (!CanDisplace(p, value, s, reclaiming && !sameCategory)) continue;
                if (best < 0 || Worse(s, best)) best = s;
            }
            return best;
        }

        private bool CanDisplace(VoiceProtection incoming, float value, int slot, bool reclaiming)
        {
            byte victimProtection = protection[slot];
            if (victimProtection > (byte)incoming) return false;
            if (victimProtection == (byte)incoming)
            {
                if (incoming != VoiceProtection.None) return false;
                return reclaiming || score[slot] + replaceMargin < value;
            }
            return true;
        }

        private bool Worse(int a, int b)
        {
            if (protection[a] != protection[b]) return protection[a] < protection[b];
            if (score[a] != score[b]) return score[a] < score[b];
            return sequence[a] < sequence[b];
        }
    }
}
