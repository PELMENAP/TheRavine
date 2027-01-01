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

            int milestone = AgeMilestoneRule.Evaluate(reading.AgeFraction, thresholds, false, ref state);
            if (milestone == AgeMilestoneRule.None) return;

            // Only the last one is urgent, and it never cuts a message in progress.
            if (milestone == thresholds.Length - 1 && !message.IsShowing) message.Show(HudText.AgeMilestone(milestone), seconds, rank: HudMessage.Priority.World);
            else EventJournal.Add(HudText.AgeMilestone(milestone));
            UISoundSystem.Instance?.PlayNotification();
        }

        public void Reset() => AgeMilestoneRule.Reset(ref state);
    }
}
