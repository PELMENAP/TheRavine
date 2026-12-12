using TheRavine.EntityControl;

namespace TheRavine.Inventory
{
    public sealed class ColonyCuePresenter
    {
        private const double CheckInterval = 0.25;

        private readonly HudMessage message;
        private readonly float seconds;
        private readonly NestZoneCueSettings settings;
        private readonly BodyReading reading = new();
        private NestZoneCueState state;
        private double nextCheck;

        public ColonyCuePresenter(HudMessage message, float seconds, in NestZoneCueSettings settings)
        {
            this.message = message;
            this.seconds = seconds;
            this.settings = settings;
        }

        public void Tick(PlayerEntity player, double now)
        {
            if (player == null || now < nextCheck) return;
            nextCheck = now + CheckInterval;

            if (player.TryRead(reading) != BodyReadStatus.Ok) return;

            KinObserver.Set(reading.ColonyId);
            bool busy = message == null || message.IsShowing;
            if (!NestZoneCueRule.Evaluate(reading.NestDepth, reading.ColonyId, busy, now, ref state, in settings)) return;

            message.Show(HudText.NestEntered(reading.ColonyId), seconds);
            UISoundSystem.Instance?.PlayClick();
        }

        public void Reset() => NestZoneCueRule.Reset(ref state);
    }
}
