public static class SkillGraphXp
{
    public static float Aptitude(SkillGraphStore store, int index, SkillGraphTopology topology, SkillAtlas atlas)
    {
        int v = atlas.LessonSkill;
        if (v < 0 || !store.CanLearn(index, v, topology)) return 1f;
        return SkillGraphMath.Effect(store.Level(index, v), atlas.NativeCurves[v], false);
    }

    public static int Award(SkillGraphStore store, int index, int action, float now, SkillGraphTopology topology, SkillAtlas atlas,
        in SimulationRules.RulesFrame rules)
    {
        if ((uint)index >= (uint)store.Capacity || !atlas.TryGetXpRange(action, out int start, out int length)) return 0;
        int changed = 0;
        float raw = 0f;
        for (int i = 0; i < length; i++)
        {
            ref readonly var source = ref atlas.XpSourceAt(start + i);
            raw += source.Xp;
            if (store.AddXp(index, source.Skill, source.Xp, now, topology, atlas, in rules)) changed++;
        }
        float aptitude = Aptitude(store, index, topology, atlas);
        float bonus = 1f + (aptitude - 1f) * rules.SkillLessonPoolBonus;
        store.SetPool(index, store.XpPool(index) + raw * rules.SkillXpPoolShare * bonus, in rules);
        return changed;
    }
}
