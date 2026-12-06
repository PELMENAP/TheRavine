using UnityEngine.InputSystem;

using TheRavine.Base;
using TheRavine.EntityControl;

namespace TheRavine.Inventory
{
    public sealed class ColdHintPresenter
    {
        private const double CheckInterval = 1.0;

        private readonly HudMessage message;
        private readonly float seconds;
        private bool shown;
        private double nextCheck;
        private int revision;

        public ColdHintPresenter(HudMessage message, float seconds)
        {
            this.message = message;
            this.seconds = seconds;
        }

        public void Tick(PlayerEntity player, double now)
        {
            if (message == null) return;

            if (shown)
            {
                if (message.IsShowing && revision == message.Revision && AnyKeyPressed()) message.Hide();
                return;
            }

            if (player == null || now < nextCheck) return;
            nextCheck = now + CheckInterval;
            if (message.IsShowing) return;

            ref readonly var rules = ref SimulationRules.Frame;
            bool night = CreatureCore.IsNightPhase(WorldDayPhase.Value, in rules);
            bool winter = SeasonClock.IsWinter(SimulationClock.Time);
            float drain = CreatureCore.EnvironmentDrainMul(0f, night, 0f, winter, in rules);
            if (!ColdHintRule.ShouldShow(night, player.IsInsideNest(), drain, shown)) return;

            shown = true;
            message.Show(HudText.ColdAtNight, seconds);
            revision = message.Revision;
        }

        private static bool AnyKeyPressed() => Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame;
    }
}
