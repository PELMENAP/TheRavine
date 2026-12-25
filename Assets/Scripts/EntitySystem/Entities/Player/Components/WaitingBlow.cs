using Unity.Mathematics;

namespace TheRavine.EntityControl
{
    // A blow let go before the last one is over falls as soon as the body is ready, as that of an agent does.
    public struct WaitingBlow
    {
        // A blow the player could not send for this long after the wait is forgotten.
        public const double Patience = 0.5d;
        private const double RefusedWait = 0.1d;
        private const int MaxReturns = 4;

        private double readyAt;
        private double dueAt;
        private bool waiting;
        private bool sent;
        private int returns;

        public FightAct Act { get; private set; }
        public float2 Aim { get; private set; }
        public float Held { get; private set; }
        public EntityModel Target { get; private set; }

        public bool IsWaiting => waiting;
        public double Left(double now) => math.max(readyAt - now, 0d);

        public void Set(double now, FightAct act, float2 aim, float held, EntityModel target)
        {
            Act = act;
            Aim = aim;
            Held = held;
            Target = target;
            waiting = true;
            sent = false;
            returns = 0;
            dueAt = math.max(now, readyAt);
        }

        // The server told how long the next blow has to wait.
        public void Ready(double now, float seconds)
        {
            if (!(seconds > 0f)) return;
            readyAt = now + seconds;
            dueAt = math.max(dueAt, readyAt);
        }

        // True once when the blow can leave.
        public bool TryTake(double now)
        {
            if (!waiting || now < readyAt) return false;
            waiting = false;
            sent = now <= dueAt + Patience;
            return sent;
        }

        // The server found the body not ready yet, so the blow waits once more. False when there is no blow to wait or it was refused too often.
        public bool Return(double now, float seconds)
        {
            if (waiting) return true;
            if (!sent || returns >= MaxReturns) return false;
            sent = false;
            waiting = true;
            returns++;
            dueAt = readyAt = now + math.max(seconds, RefusedWait);
            return true;
        }

        public void Clear()
        {
            waiting = false;
            sent = false;
            Target = null;
        }
    }
}
