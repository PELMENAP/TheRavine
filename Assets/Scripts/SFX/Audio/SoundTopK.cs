namespace TheRavine.SFX.Audio
{
    public struct SoundCandidate
    {
        public SoundRequest Request;
        public SoundCueChoice Choice;
        public float Score;
        public float Distance;
        public long Cell;
        public int Family;
        public int Level;
        public float Cooldown;
    }

    public sealed class SoundTopK
    {
        private readonly SoundCandidate[] items;
        private int count;

        public SoundTopK(int capacity)
        {
            items = new SoundCandidate[capacity < 1 ? 1 : capacity];
        }

        public int Capacity => items.Length;
        public int Count => count;

        public ref readonly SoundCandidate At(int index) => ref items[index];

        public bool Offer(in SoundCandidate candidate, out SoundCandidate loser)
        {
            if (count < items.Length)
            {
                Insert(in candidate);
                loser = default;
                return false;
            }

            if (!(candidate.Score > items[count - 1].Score))
            {
                loser = candidate;
                return true;
            }

            loser = items[count - 1];
            count--;
            Insert(in candidate);
            return true;
        }

        public int FindIdentity(int family, long cell, int level)
        {
            for (int i = 0; i < count; i++)
            {
                ref SoundCandidate c = ref items[i];
                if (c.Cell == cell && c.Family == family && c.Level == level) return i;
            }
            return -1;
        }

        public void RemoveAt(int index)
        {
            for (int i = index; i < count - 1; i++) items[i] = items[i + 1];
            count--;
        }

        public void Clear()
        {
            count = 0;
        }

        private void Insert(in SoundCandidate candidate)
        {
            int at = count;
            while (at > 0 && items[at - 1].Score < candidate.Score)
            {
                items[at] = items[at - 1];
                at--;
            }
            items[at] = candidate;
            count++;
        }
    }
}
