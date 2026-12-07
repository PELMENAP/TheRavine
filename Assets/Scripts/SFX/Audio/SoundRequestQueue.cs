namespace TheRavine.SFX.Audio
{
    public enum SubmitResult : byte { Accepted, NoListener, InvalidCue, OutOfRange, Full }

    public sealed class SoundRequestQueue
    {
        private readonly SoundRequest[] ordinary;
        private readonly SoundRequest[] critical;
        private int ordinaryHead;
        private int ordinaryCount;
        private int criticalHead;
        private int criticalCount;

        public SoundRequestQueue(int ordinaryCapacity, int criticalCapacity)
        {
            ordinary = new SoundRequest[ordinaryCapacity < 1 ? 1 : ordinaryCapacity];
            critical = new SoundRequest[criticalCapacity < 1 ? 1 : criticalCapacity];
        }

        public int OrdinaryCapacity => ordinary.Length;
        public int CriticalCapacity => critical.Length;
        public int OrdinaryCount => ordinaryCount;
        public int CriticalCount => criticalCount;
        public int DroppedOrdinary { get; private set; }
        public int DroppedCritical { get; private set; }

        public SubmitResult SubmitOrdinary(in SoundRequest request)
        {
            if (ordinaryCount == ordinary.Length)
            {
                DroppedOrdinary++;
                return SubmitResult.Full;
            }
            int tail = ordinaryHead + ordinaryCount;
            if (tail >= ordinary.Length) tail -= ordinary.Length;
            ordinary[tail] = request;
            ordinaryCount++;
            return SubmitResult.Accepted;
        }

        public SubmitResult SubmitCritical(in SoundRequest request)
        {
            if (criticalCount == critical.Length)
            {
                criticalHead++;
                if (criticalHead == critical.Length) criticalHead = 0;
                criticalCount--;
                DroppedCritical++;
            }
            int tail = criticalHead + criticalCount;
            if (tail >= critical.Length) tail -= critical.Length;
            critical[tail] = request;
            criticalCount++;
            return SubmitResult.Accepted;
        }

        public bool TryDequeueCritical(out SoundRequest request)
        {
            if (criticalCount == 0)
            {
                request = default;
                return false;
            }
            request = critical[criticalHead];
            criticalHead++;
            if (criticalHead == critical.Length) criticalHead = 0;
            criticalCount--;
            return true;
        }

        public bool TryDequeueOrdinary(out SoundRequest request)
        {
            if (ordinaryCount == 0)
            {
                request = default;
                return false;
            }
            request = ordinary[ordinaryHead];
            ordinaryHead++;
            if (ordinaryHead == ordinary.Length) ordinaryHead = 0;
            ordinaryCount--;
            return true;
        }

        public void Clear()
        {
            ordinaryHead = 0;
            ordinaryCount = 0;
            criticalHead = 0;
            criticalCount = 0;
        }
    }
}
