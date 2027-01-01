using NUnit.Framework;
using Unity.Mathematics;

[Category("Core")]
public class BuildingShieldTests : BuildingWorldFixture
{
    [SetUp]
    public void SetUp() => Build();

    [TearDown]
    public void TearDown() => Release();

    private BuildSite Walled()
    {
        var site = StartFlat(WalledGenes(0f, 2f));
        for (int i = 0; i < 200 && site.Missing > 0; i++)
            BuildingWorks.Work(site, Body(1000f), null, Colony.Stats, new Stock(100), Map, Registry, Self, 20f, in SimulationRules.Frame, 1d, out _);
        return site;
    }

    private float WarmthLost(float keep)
    {
        var field = new WarmthField(1f, 64);
        field.Add(field.Index(Colony.Nest.Position), 100f);
        float lost = BuildingShield.Decay(field, Colonies, keep, in SimulationRules.Frame);
        Assert.AreEqual(100f - lost, field.Total, 1e-3f);
        return lost;
    }

    private float Bite()
    {
        Colony.Nest.Storage = 100f;
        var raider = Colonies.Add(new float2(300f, 300f), null, 4);
        return NestRaid.Bite(Colony, raider.ColonyId, Colony.Nest.Position, in SimulationRules.Frame);
    }

    [Test]
    public void HeatProtectionUsesTheStrongestShareOnceAndResetsAllBuckets()
    {
        const int count = 512;
        var field = new WarmthField(1f, count);
        for (int i = 0; i < count; i++)
        {
            field.Add(i, 8f);
            field.Protect(i, 0.25f);
            field.Protect(i, 0.75f);
            field.Protect(i, 0.5f);
        }
        Assert.AreEqual(count, field.DecayProtected(0.5f));
        Assert.AreEqual(7f * count, field.Total);
        Assert.AreEqual(7f, field.Read(count - 1));
        Assert.AreEqual(3.5f * count, field.DecayProtected(0.5f));
        Assert.AreEqual(3.5f * count, field.Total);
    }

    [Test]
    public void WallsAroundTheNestHoldBackWarmthLoss()
    {
        float open = WarmthLost(0.5f);
        Assert.AreEqual(50f, open, 1e-3f);

        var site = Walled();
        Assert.Greater(site.Enclosure, 0f);
        float walled = WarmthLost(0.5f);
        Assert.Less(walled, open);
        Assert.AreEqual(open * (1f - SimulationRules.Frame.BuildingWarmthShield * site.Enclosure), walled, 1e-3f);
    }

    [Test]
    public void WallsHoldBackWarmthAcrossTheWholeFootprint()
    {
        var site = Walled();
        float2 corner = site.Position + new float2(site.Plan.HalfX, 0f);
        var field = new WarmthField(1f, 64);
        field.Add(field.Index(corner), 100f);
        float lost = BuildingShield.Decay(field, Colonies, 0.5f, in SimulationRules.Frame);
        Assert.AreEqual(100f - lost, field.Total, 1e-3f);
        Assert.AreEqual(50f * (1f - SimulationRules.Frame.BuildingWarmthShield * site.Enclosure), lost, 1e-3f);
    }

    [Test]
    public void TheWarmthRuleCanBeSwitchedOff()
    {
        Walled();
        SetRule("buildingWarmthShield", 0f);
        Assert.AreEqual(50f, WarmthLost(0.5f), 1e-3f);
    }

    [Test]
    public void TheFlagSwitchesTheWarmthRuleOff()
    {
        Walled();
        SetRule("buildingsEnabled", false);
        Assert.AreEqual(50f, WarmthLost(0.5f), 1e-3f);
    }

    [Test]
    public void StorageInsideWallsLosesLessToARaid()
    {
        float open = Bite();
        Assert.AreEqual(SimulationRules.Frame.NestRaidPortion, open, 1e-4f);

        var site = Walled();
        float walled = Bite();
        Assert.Less(walled, open);
        float weight = SimulationRules.Frame.BuildingRaidStorageWeight;
        float kept = SimulationRules.Frame.BuildingRaidShield * site.Enclosure * ((1f - weight) + weight * site.Plan.StorageShare);
        Assert.AreEqual(open * (1f - kept), walled, 1e-4f);
    }

    [Test]
    public void TheRaidRuleCanBeSwitchedOff()
    {
        Walled();
        SetRule("buildingRaidShield", 0f);
        Assert.AreEqual(SimulationRules.Frame.NestRaidPortion, Bite(), 1e-4f);
    }

    [Test]
    public void TheFlagSwitchesTheRaidRuleOff()
    {
        Walled();
        SetRule("buildingsEnabled", false);
        Assert.AreEqual(SimulationRules.Frame.NestRaidPortion, Bite(), 1e-4f);
    }

    [Test]
    public void AGapInTheWallsLowersTheEnclosure()
    {
        var site = Walled();
        float full = site.Enclosure;
        for (int i = 0; i < site.Plan.CellCount; i++)
        {
            if (site.Plan.CellAt(i).Level != 0 || !site.IsStanding(i)) continue;
            site.MarkGone(i);
            break;
        }
        Assert.Less(site.Enclosure, full);
    }
}
