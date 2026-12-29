using System;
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
        private readonly BodyReading reading = new();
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

            if (player.TryRead(reading) != BodyReadStatus.Ok) return;

            bool night = CreatureCore.IsNightPhase(WorldDayPhase.Value, in SimulationRules.Frame);
            bool inNest = false;
            float drain = 0f;
            int count = Math.Min(reading.Count, reading.Rows.Length);
            for (int i = 0; i < count; i++)
            {
                ref readonly Reason row = ref reading.Rows[i];
                if (row.Kind == ReasonKind.ReliefNest) inNest = row.Met;
                else if (row.Kind == ReasonKind.ColdDrain) drain = row.Value;
            }
            if (!ColdHintRule.ShouldShow(night, inNest, drain, shown)) return;

            shown = true;
            message.Show(HudText.ColdAtNight, seconds, rank: HudMessage.Priority.Hint);
            revision = message.Revision;
        }

        private static bool AnyKeyPressed() => Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame;
    }
}
