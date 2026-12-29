public struct SkillModifiers
{
    public float Speed;
    public float RunSpeed;
    public float MoveEnergyCost;
    public float Attack;
    public float Cooldown;
    public float GroupBonus;
    public float DamageTaken;
    public float Health;
    public float RestHeal;
    public float EnergyCapacity;
    public float EatSpeed;
    public float Detection;
    public float Carry;
    public float StoreEfficiency;
    public float Feed;
    public float ReproduceCost;

    public float DashReach;
    public float ChargeRate;
    public float GuardCost;
    public float DodgeChance;
    public float KnockbackTaken;
    public float MineSpeed;
    public float ToolWear;
    public float CraftMatch;
    public float CraftCost;
    public float SalvageChance;
    public float FlameEfficiency;
    public float BuildEfficiency;
    public float GatherYield;
    public float HandleWeight;
    public float ColdResist;
    public float SlopePenalty;
    public float HazardResist;
    public float StressGain;
    public float WillCost;
    public float SpatialMemory;
    public float FamiliarityRate;
    public float LessonGain;

    public static SkillModifiers Neutral => new()
    {
        Speed = 1f, RunSpeed = 1f, MoveEnergyCost = 1f, Attack = 1f, Cooldown = 1f, GroupBonus = 1f, DamageTaken = 1f,
        Health = 1f, RestHeal = 1f, EnergyCapacity = 1f, EatSpeed = 1f, Detection = 1f, Carry = 1f,
        StoreEfficiency = 1f, Feed = 1f, ReproduceCost = 1f,
        DashReach = 1f,
        ChargeRate = 1f,
        GuardCost = 1f,
        DodgeChance = 1f,
        KnockbackTaken = 1f,
        MineSpeed = 1f,
        ToolWear = 1f,
        CraftMatch = 1f,
        CraftCost = 1f,
        SalvageChance = 1f,
        FlameEfficiency = 1f,
        BuildEfficiency = 1f,
        GatherYield = 1f,
        HandleWeight = 1f,
        ColdResist = 1f,
        SlopePenalty = 1f,
        HazardResist = 1f,
        StressGain = 1f,
        WillCost = 1f,
        SpatialMemory = 1f,
        FamiliarityRate = 1f,
        LessonGain = 1f,
    };

    public static SkillModifiers From(SkillGraphStore store, int index, SkillGraphTopology topology, SkillAtlas atlas)
    {
        var m = Neutral;
        if ((uint)index >= (uint)store.Capacity) return m;
        var curves = atlas.NativeCurves;
        var channels = atlas.NativeChannels;
        var dividers = atlas.NativeDividers;
        var levels = store.Levels;
        int baseIndex = index * store.SkillCount;
        ulong usable = topology.ComponentOf(store.Root(index)) & ~topology.PrunedMask;
        for (int v = 0; v < store.SkillCount; v++)
        {
            var channel = (SkillChannel)channels[v];
            if (channel == SkillChannel.None || ((usable >> v) & 1ul) == 0ul) continue;
            m.Multiply(channel, SkillGraphMath.Effect(levels[baseIndex + v], curves[v], dividers[v] != 0));
        }
        return m;
    }

    public float Get(SkillChannel channel)
    {
        switch (channel)
        {
            case SkillChannel.Speed: return Speed;
            case SkillChannel.RunSpeed: return RunSpeed;
            case SkillChannel.MoveEnergyCost: return MoveEnergyCost;
            case SkillChannel.Attack: return Attack;
            case SkillChannel.Cooldown: return Cooldown;
            case SkillChannel.GroupBonus: return GroupBonus;
            case SkillChannel.DamageTaken: return DamageTaken;
            case SkillChannel.Health: return Health;
            case SkillChannel.RestHeal: return RestHeal;
            case SkillChannel.EnergyCapacity: return EnergyCapacity;
            case SkillChannel.EatSpeed: return EatSpeed;
            case SkillChannel.Detection: return Detection;
            case SkillChannel.Carry: return Carry;
            case SkillChannel.StoreEfficiency: return StoreEfficiency;
            case SkillChannel.Feed: return Feed;
            case SkillChannel.ReproduceCost: return ReproduceCost;
            case SkillChannel.DashReach: return DashReach;
            case SkillChannel.ChargeRate: return ChargeRate;
            case SkillChannel.GuardCost: return GuardCost;
            case SkillChannel.DodgeChance: return DodgeChance;
            case SkillChannel.KnockbackTaken: return KnockbackTaken;
            case SkillChannel.MineSpeed: return MineSpeed;
            case SkillChannel.ToolWear: return ToolWear;
            case SkillChannel.CraftMatch: return CraftMatch;
            case SkillChannel.CraftCost: return CraftCost;
            case SkillChannel.SalvageChance: return SalvageChance;
            case SkillChannel.FlameEfficiency: return FlameEfficiency;
            case SkillChannel.BuildEfficiency: return BuildEfficiency;
            case SkillChannel.GatherYield: return GatherYield;
            case SkillChannel.HandleWeight: return HandleWeight;
            case SkillChannel.ColdResist: return ColdResist;
            case SkillChannel.SlopePenalty: return SlopePenalty;
            case SkillChannel.HazardResist: return HazardResist;
            case SkillChannel.StressGain: return StressGain;
            case SkillChannel.WillCost: return WillCost;
            case SkillChannel.SpatialMemory: return SpatialMemory;
            case SkillChannel.FamiliarityRate: return FamiliarityRate;
            case SkillChannel.LessonGain: return LessonGain;
            default: return 1f;
        }
    }

    public void Multiply(SkillChannel channel, float factor)
    {
        switch (channel)
        {
            case SkillChannel.Speed: Speed *= factor; break;
            case SkillChannel.RunSpeed: RunSpeed *= factor; break;
            case SkillChannel.MoveEnergyCost: MoveEnergyCost *= factor; break;
            case SkillChannel.Attack: Attack *= factor; break;
            case SkillChannel.Cooldown: Cooldown *= factor; break;
            case SkillChannel.GroupBonus: GroupBonus *= factor; break;
            case SkillChannel.DamageTaken: DamageTaken *= factor; break;
            case SkillChannel.Health: Health *= factor; break;
            case SkillChannel.RestHeal: RestHeal *= factor; break;
            case SkillChannel.EnergyCapacity: EnergyCapacity *= factor; break;
            case SkillChannel.EatSpeed: EatSpeed *= factor; break;
            case SkillChannel.Detection: Detection *= factor; break;
            case SkillChannel.Carry: Carry *= factor; break;
            case SkillChannel.StoreEfficiency: StoreEfficiency *= factor; break;
            case SkillChannel.Feed: Feed *= factor; break;
            case SkillChannel.ReproduceCost: ReproduceCost *= factor; break;
            case SkillChannel.DashReach: DashReach *= factor; break;
            case SkillChannel.ChargeRate: ChargeRate *= factor; break;
            case SkillChannel.GuardCost: GuardCost *= factor; break;
            case SkillChannel.DodgeChance: DodgeChance *= factor; break;
            case SkillChannel.KnockbackTaken: KnockbackTaken *= factor; break;
            case SkillChannel.MineSpeed: MineSpeed *= factor; break;
            case SkillChannel.ToolWear: ToolWear *= factor; break;
            case SkillChannel.CraftMatch: CraftMatch *= factor; break;
            case SkillChannel.CraftCost: CraftCost *= factor; break;
            case SkillChannel.SalvageChance: SalvageChance *= factor; break;
            case SkillChannel.FlameEfficiency: FlameEfficiency *= factor; break;
            case SkillChannel.BuildEfficiency: BuildEfficiency *= factor; break;
            case SkillChannel.GatherYield: GatherYield *= factor; break;
            case SkillChannel.HandleWeight: HandleWeight *= factor; break;
            case SkillChannel.ColdResist: ColdResist *= factor; break;
            case SkillChannel.SlopePenalty: SlopePenalty *= factor; break;
            case SkillChannel.HazardResist: HazardResist *= factor; break;
            case SkillChannel.StressGain: StressGain *= factor; break;
            case SkillChannel.WillCost: WillCost *= factor; break;
            case SkillChannel.SpatialMemory: SpatialMemory *= factor; break;
            case SkillChannel.FamiliarityRate: FamiliarityRate *= factor; break;
            case SkillChannel.LessonGain: LessonGain *= factor; break;
        }
    }
}
