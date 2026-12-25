using Unity.Mathematics;

namespace TheRavine.EntityControl
{
    // One click strikes, two in a row lunge: the first waits for the second as long as the window lasts.
    public struct StrikeClicks
    {
        private bool waiting;
        private double until;
        private float2 aim;

        // True when this click is the second one.
        public bool Click(double now, float window, float2 direction)
        {
            aim = direction;
            if (waiting && now <= until)
            {
                waiting = false;
                return true;
            }
            waiting = true;
            until = now + math.max(window, 0f);
            return false;
        }

        // True once when a single click is due.
        public bool TryTake(double now, out float2 direction)
        {
            direction = aim;
            if (!waiting || now <= until) return false;
            waiting = false;
            return true;
        }

        public void Cancel() => waiting = false;
    }
}
