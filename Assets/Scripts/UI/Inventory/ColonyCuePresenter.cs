using Unity.Mathematics;
using UnityEngine;

using TheRavine.EntityControl;

namespace TheRavine.Inventory
{
    public sealed class ColonyCuePresenter
    {
        private const double CheckInterval = 0.25;

        private readonly NestZoneCueSettings settings;
        private readonly BodyReading reading = new();
        private NestZoneCueState state;
        private double nextCheck;

        public ColonyCuePresenter(in NestZoneCueSettings settings)
        {
            this.settings = settings;
        }

        public void Tick(PlayerEntity player, double now)
        {
            if (player == null || now < nextCheck) return;
            nextCheck = now + CheckInterval;

            if (!player.IsDisposed)
            {
                Vector3 at = player.GetEntityComponent<TransformComponent>().GetEntityPosition();
                LabelView.SetObserver(new float2(at.x, at.z));
            }
            if (player.TryRead(reading) != BodyReadStatus.Ok) return;

            KinObserver.Set(reading.ColonyId);
            if (!NestZoneCueRule.Evaluate(reading.NestDepth, reading.ColonyId, false, now, ref state, in settings)) return;

            EventJournal.Add(HudText.NestEntered(reading.ColonyId));
            UISoundSystem.Instance?.PlayNotification();
        }

        public void Reset() => NestZoneCueRule.Reset(ref state);
    }
}
