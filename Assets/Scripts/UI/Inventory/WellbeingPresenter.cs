using TheRavine.EntityControl;

namespace TheRavine.Inventory
{
    // Tells the music whether the local body has all it needs.
    public sealed class WellbeingPresenter
    {
        private const double CheckInterval = 1.0;

        private readonly WellbeingSettings settings;
        private WellbeingState state;
        private double nextCheck;

        public WellbeingPresenter(in WellbeingSettings settings) => this.settings = settings;

        public void Tick(PlayerEntity player, double now)
        {
            if (player == null || now < nextCheck) return;
            nextCheck = now + CheckInterval;

            CreatureCore.ReadVitals(player.IsDisposed ? null : player.GetEntityComponent<StatsComponent>(), null, out float health, out float energy, out _);
            MusicSystem.Instance?.SetWellbeing(WellbeingRule.Evaluate(health, energy, now, in settings, ref state));
        }

        public void Reset()
        {
            state = default;
            MusicSystem.Instance?.SetWellbeing(false);
        }
    }
}
