using Unity.Mathematics;

public partial class EntityModel : ISkillPractice
{
    private SkillPractice _practiceTime;
    public SkillModifiers Practice { get; private set; } = SkillModifiers.Neutral;
    public void PracticeAction(EntityAction action) => AwardSkill((int)action);
    public void Train(SkillEvent ev) => AwardSkill((int)ev);

    // Taking teaches when the thing is put, and both teach only for a thing that came far enough: moving it back and forth on one spot is no work.
    public void AwardSkillXp(int action)
    {
        if (action == (int)EntityAction.MoveTo || action == (int)EntityAction.Rest) return;
        ref readonly var r = ref SimulationRules.Frame;
        if (!r.HandleEnabled || (action != (int)EntityAction.Take && action != (int)EntityAction.Put))
        {
            AwardSkill(action);
            return;
        }

        float moved = _movedDistance;
        _movedDistance = -1f;
        if (action != (int)EntityAction.Put || !(moved >= r.HandleXpMinDistance)) return;
        Train(SkillEvent.Handle);
        AwardSkill((int)EntityAction.Take);
        AwardSkill((int)EntityAction.Put);
    }

    private void AwardSkill(int action)
    {
        var colony = Colony;
        if (_skills == null || colony == null || colony.SkillTopology == null || (uint)ManagerIndex >= (uint)_skills.Capacity) return;
        SkillGraphXp.Award(_skills, ManagerIndex, action, SimulationClock.Time, colony.SkillTopology, SkillAtlas.Active, in SimulationRules.Frame);
        if (_economy != null)
            LessonXp.Apply(_economy.Lessons, EntityId, _skills, ManagerIndex, action, SimulationClock.Time, colony.SkillTopology,
                SkillAtlas.Active, in SimulationRules.Frame);
    }

    // A snapshot of the body at the solver interval. No plan, action logits or brain context.
    internal void ReadSkillNeeds(System.Span<float> needs)
    {
        needs.Clear();
        float fatigue = Stats != null && Stats.MaxEnergy > 0f ? 1f - math.saturate(Stats.En / Stats.MaxEnergy) : 0f;
        float injury = Stats != null && Stats.MaxHealth > 0f ? 1f - math.saturate(Stats.Hp / Stats.MaxHealth) : 0f;
        bool threatened = SensesThreat;
        needs[(int)SkillNeed.Hunger] = IsHungry ? 1f : fatigue;
        needs[(int)SkillNeed.Danger] = threatened ? 1f : injury;
        needs[(int)SkillNeed.Mind] = math.saturate(Stress);
        needs[(int)SkillNeed.Thermal] = _winter && !IsAtNest ? 1f : 0f;
        needs[(int)SkillNeed.Mobility] = Travelling || CurrentGroundSpeed < 1f ? fatigue : 0f;
        needs[(int)SkillNeed.Storage] = Carrying > 0f || HasHeldObject ? 1f : 0f;
        needs[(int)SkillNeed.Industry] = HasBuildingMaterial || HeldIsStone ? 1f : 0f;
        needs[(int)SkillNeed.Craft] = HasHeldObject && !HeldQuality.IsSound ? 1f : 0f;
        needs[(int)SkillNeed.Aggression] = threatened && Caste == Caste.Soldier ? 1f : 0f;
        needs[(int)SkillNeed.Care] = Caste == Caste.Nurse && IsAtNest ? 1f : 0f;
        needs[(int)SkillNeed.Social] = _playerValid || ValidForeign != null ? 1f - math.saturate(Familiarity) : 0f;
    }

    public float SkillLevel(int skill)
        => _skills != null && (uint)ManagerIndex < (uint)_skills.Capacity && (uint)skill < (uint)SkillAtlas.Active.Count
            ? _skills.Level(ManagerIndex, skill) : 0f;

    public bool CanLearnSkill(int skill)
        => _skills != null && Colony != null && Colony.SkillTopology != null && _skills.CanLearn(ManagerIndex, skill, Colony.SkillTopology);

    private void RefreshSkillTuning()
    {
        if (_skills == null || (uint)ManagerIndex >= (uint)_skills.Capacity || !_skills.IsDirty(ManagerIndex)) return;
        _skills.ClearDirty(ManagerIndex);
        ApplyTuning();
    }

    public float SkillIndex => SkillInput.Index(_skillInput);

    public float[] SkillFrame => SkillInput.ForColony(Colony, _skillInput);

    private SkillModifiers CurrentSkillModifiers()
    {
        var colony = Colony;
        if (_skills == null || colony == null || colony.SkillTopology == null || (uint)ManagerIndex >= (uint)_skills.Capacity)
            return SkillModifiers.Neutral;
        return SkillModifiers.From(_skills, ManagerIndex, colony.SkillTopology, SkillAtlas.Active);
    }

    private void ApplyTuning(bool recordFlow = true)
    {
        var skills = CurrentSkillModifiers();
        Practice = skills;
        Stats.FamiliarityRate = skills.FamiliarityRate;
        SkillInput.Encode(in skills, SimulationRules.Frame.SkillInputScale, _skillInput);
        _casteMods = CasteModifiers.Combine(in _roleMods, in skills);
        RestHealMul = _casteMods.RestHeal;

        var tuning = EntityTuning.Express(in _baseTuning, in Brain.Context.CoordMLP.Params, in _roleMods, in skills);
        Tuning = tuning;
        float bodyBefore = BodyEnergy;
        Stats.Rescale(tuning.MaxHealth, tuning.MaxEnergy);
        Digestion.Resize(tuning.MaxEnergy * SimulationRules.Active.StomachCapacityFraction);
        if (recordFlow) _ledger.Flows.RescaleNet += BodyEnergy - bodyBefore;
        Vectorizer?.SetMaxima(tuning.MaxHealth, tuning.MaxEnergy);
    }
}
