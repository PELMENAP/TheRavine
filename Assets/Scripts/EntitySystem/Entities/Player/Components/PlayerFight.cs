using Unity.Mathematics;

using TheRavine.Base;

namespace TheRavine.EntityControl
{
    public enum FightAct : byte
    {
        Strike,
        Lunge,
        Guard,
        Dodge,
        Count,
    }

    public enum FightResult : byte
    {
        Done,
        Critter,
        Escaped,
        Air,
        Kin,
        Recovering,
        Tired,
        Dead,
        NotReady,
    }

    // What a strike did, for the signal at the place of the blow.
    public struct StrikeReport
    {
        public BlowResult Blow;
        public float3 At;
        // A struck player reports the blow itself.
        public bool Silent;
    }

    // The choice of a target by direction: an agent takes its target from perception, a player points at it.
    public static class PlayerFight
    {
        private static readonly EntityModel[] Near = new EntityModel[64];

        public static Stance StanceOf(FightAct act) => act switch
        {
            FightAct.Guard => Stance.Guard,
            FightAct.Dodge => Stance.Dodge,
            _ => Stance.None,
        };

        public static UiElement RecoveryOf(FightAct act) => act switch
        {
            FightAct.Guard => UiElement.BlockRecovery,
            FightAct.Dodge => UiElement.DodgeRecovery,
            _ => UiElement.StrikeRecovery,
        };

        public static float ArcCos(float degrees) => math.cos(math.radians(math.clamp(degrees, 0f, 360f) * 0.5f));

        // A nearer target wins, and of two equally near ones the one closer to the aim. Negative when out of reach or outside the arc.
        public static float Score(float2 from, float2 aim, float2 to, float reach, float arcCos)
        {
            float2 way = to - from;
            float d = math.length(way);
            if (d > reach) return -1f;
            if (d < 1e-3f) return 0f;
            float along = math.dot(way / d, aim);
            return along < arcCos ? -1f : d * (2f - along);
        }

        // As for agents, the own colony is no prey unless a virus says so.
        public static bool IsPrey(PlayerBody body, ColonyState other, in SimulationRules.RulesFrame r)
        {
            if (body.Colony == null || body.Colony.IsWild || !ReferenceEquals(body.Colony, other)) return true;
            var virology = body.Virology;
            return r.FrenzyTargetsOwnColony && virology != null && virology.Modifiers.BiteSeek >= r.BiteSeekOwnThreshold;
        }

        public static HuntTarget Pick(PlayerBody body, EntitySpatialGrid grid, PlayerPresence players, float3 from, float2 aim, float reach,
            float arcCos, in SimulationRules.RulesFrame r, out bool kin)
        {
            kin = false;
            HuntTarget best = default;
            float bestScore = float.MaxValue;
            int found = grid != null ? grid.FindInRadius(from, null, reach, Near) : 0;
            for (int i = 0; i < found; i++)
            {
                var e = Near[i];
                Near[i] = null;
                if (e == null || e.IsDisposed || e.IsDeathPending) continue;
                float score = Score(from.xz, aim, e.Position2D, reach, arcCos);
                if (score < 0f || score >= bestScore) continue;
                if (!IsPrey(body, e.Colony, in r))
                {
                    kin = true;
                    continue;
                }
                bestScore = score;
                best = new HuntTarget(e, null);
            }

            int count = players != null ? players.Count : 0;
            for (int i = 0; i < count; i++)
            {
                var other = players.BodyAt(i);
                if (other == null || ReferenceEquals(other, body) || !other.IsAvailable) continue;
                float score = Score(from.xz, aim, players.PositionAt(i), reach, arcCos);
                if (score < 0f || score >= bestScore) continue;
                if (!IsPrey(body, other.Colony, in r))
                {
                    kin = true;
                    continue;
                }
                bestScore = score;
                best = new HuntTarget(null, players.TransformAt(i));
            }
            return best;
        }

        public static int CountAllies(EntitySpatialGrid grid, in HuntTarget target, SimulationRules r)
        {
            if (grid == null) return 0;
            int found = grid.FindInRadius(target.Position, target.Entity, r.GroupAttackRadius, Near);
            return CombatLaw.CountAllies(Near, found, null, r);
        }
    }
}
