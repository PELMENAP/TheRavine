using Unity.Mathematics;

public interface ISkillPractice
{
    void PracticeAction(EntityAction action);
    void Train(SkillEvent ev);
}

// Accumulate only qualifying simulation seconds. No callbacks or boxing on the tick path.
public struct SkillPractice
{
    private float move, run, terrain, route, rest, cold, flame, stress, will, social;
    private double nextHazard;

    public static int Gather(int amount, float yield, float roll)
    {
        float bonus = amount * (yield - 1f);
        int whole = (int)math.floor(bonus);
        return amount + whole + (roll < bonus - whole ? 1 : 0);
    }

    public static float Ground(float speed, float penalty)
        => speed > 0f && speed < 1f && penalty > 0f ? 1f - (1f - speed) * penalty : speed;

    private static bool Due(ref float clock, float dt)
    {
        if (!(dt > 0f)) return false;
        clock += dt;
        float interval = SimulationRules.Frame.SkillMoveXpSeconds;
        if (clock < interval) return false;
        clock -= interval;
        return true;
    }

    public void Move(ISkillPractice owner, float3 seconds, bool familiar)
    {
        if (Due(ref move, seconds.x)) owner.PracticeAction(EntityAction.MoveTo);
        if (Due(ref run, seconds.y)) owner.Train(SkillEvent.Sprint);
        if (Due(ref terrain, seconds.z)) owner.Train(SkillEvent.Terrain);
        if (familiar && Due(ref route, seconds.x)) owner.Train(SkillEvent.Route);
    }

    public void Live(ISkillPractice owner, float dt, bool resting, bool winter, bool lit, bool tense, bool nearby)
    {
        if (resting && Due(ref rest, dt)) owner.PracticeAction(EntityAction.Rest);
        if (winter && Due(ref cold, dt)) owner.Train(SkillEvent.Cold);
        if (lit && Due(ref flame, dt)) owner.Train(SkillEvent.Flame);
        if (tense && Due(ref stress, dt)) owner.Train(SkillEvent.Stress);
        if (nearby && Due(ref social, dt)) owner.Train(SkillEvent.Social);
    }

    public void Will(ISkillPractice owner, float dt)
    {
        if (Due(ref will, dt)) owner.Train(SkillEvent.Will);
    }

    public void Hazard(ISkillPractice owner)
    {
        double now = SimulationClock.TimeD;
        if (now < nextHazard) return;
        nextHazard = now + SimulationRules.Frame.SkillMoveXpSeconds;
        owner.Train(SkillEvent.Hazard);
    }
}
