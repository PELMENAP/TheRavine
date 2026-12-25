using Unity.Mathematics;

namespace TheRavine.EntityControl
{
    // One press strikes, a second one soon after a short first lunges, and each blow is as strong as its hold was timed.
    // A short press waits for the second one; a held one leaves at its release.
    public struct StrikeClicks
    {
        private bool waiting;
        private double until;
        private float2 aim;
        private float held;
        private bool pressed;
        private bool second;
        private double pressTime;

        public bool IsPressed => pressed;
        public bool IsSecond => pressed && second;
        public float HeldAt(double now) => pressed ? (float)math.max(now - pressTime, 0d) : 0f;

        public void Press(double now)
        {
            if (pressed) return;
            pressed = true;
            pressTime = now;
            second = waiting && now <= until;
        }

        // True when the blow leaves at once.
        public bool Release(double now, float window, float2 direction, out FightAct act, out float seconds)
        {
            act = FightAct.Strike;
            Press(now);
            seconds = HeldAt(now);
            pressed = false;
            if (second || seconds >= window)
            {
                if (second) act = FightAct.Lunge;
                second = false;
                waiting = false;
                return true;
            }
            waiting = true;
            until = now + math.max(window, 0f);
            aim = direction;
            held = seconds;
            return false;
        }

        // The press became a turn of the view. A short press before it still strikes.
        public void Drop()
        {
            pressed = false;
            second = false;
        }

        // True once when a short press is due.
        public bool TryTake(double now, out float2 direction, out float seconds)
        {
            direction = aim;
            seconds = held;
            if (!waiting || now <= until || IsSecond) return false;
            waiting = false;
            return true;
        }

        public void Cancel()
        {
            waiting = false;
            Drop();
        }
    }
}
