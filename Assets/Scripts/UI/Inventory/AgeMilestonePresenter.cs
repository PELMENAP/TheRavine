using TheRavine.EntityControl;

namespace TheRavine.Inventory
{
    public sealed class AgeMilestonePresenter
    {
        private const double CheckInterval = 1.0;

        private readonly HudMessage message;
        private readonly float seconds;
        private readonly float[] thresholds;
        private readonly BodyReading reading = new();
        private AgeMilestoneState state;
        private double nextCheck;

        public AgeMilestonePresenter(HudMessage message, float seconds, float[] thresholds)
        {
            this.message = message;
            this.seconds = seconds;
            this.thresholds = thresholds;
        }

        public void Tick(PlayerEntity player, double now)
        {
            if (message == null || player == null || now < nextCheck) return;
            nextCheck = now + CheckInterval;

            if (player.TryRead(reading) != BodyReadStatus.Ok) return;

            int milestone = AgeMilestoneRule.Evaluate(reading.AgeFraction, thresholds, message.IsShowing, ref state);
            if (milestone == AgeMilestoneRule.None) return;

            message.Show(HudText.AgeMilestone(milestone), seconds);
            UISoundSystem.Instance?.PlayClick();
        }

        public void Reset() => AgeMilestoneRule.Reset(ref state);
    }
}
