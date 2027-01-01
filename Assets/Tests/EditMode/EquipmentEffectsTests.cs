using System.Collections.Generic;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.EntityControl;
using Unity.Mathematics;
using UnityEngine;

[Category("Core")]
public class EquipmentEffectsTests
{
    private sealed class FakeStore : IIntStore
    {
        private readonly Dictionary<string, int> _data = new();
        public int Load(string key, int fallback) => _data.TryGetValue(key, out int value) ? value : fallback;
        public void Save(string key, int value) => _data[key] = value;
    }

    private SimulationRules _rules;
    private ObjectInfo _cloak;
    private ObjectInfo _hood;
    private ObjectInfo _boots;
    private ObjectInfo _binoculars;
    private ObjectInfo _barometer;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _cloak = MakeGear(101, "ThreadCloak", cold: 0.72f, damage: 0.80f, hitWear: 0.25f, coldWear: 0.10f);
        _hood = MakeGear(102, "FiberHood", cold: 0.85f, toxin: 0.70f, coldWear: 0.10f);
        _boots = MakeGear(103, "WovenBoots", cold: 0.90f, damage: 0.90f, compaction: 0.65f, hitWear: 0.20f);
        _binoculars = MakeGear(104, "FieldBinoculars", camDist: 10f, camFov: -10f);
        _barometer = MakeGear(105, "BoneBarometer", uiUnlock: (int)UiElement.WeatherIndicator, hitWear: 0.50f);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (ObjectInfo info in new[] { _cloak, _hood, _boots, _binoculars, _barometer })
        {
            if (info == null) continue;
            if (info.InventoryItemInfo != null) Object.DestroyImmediate(info.InventoryItemInfo);
            Object.DestroyImmediate(info);
        }
        TestRules.Release(_rules);
    }

    private static ObjectInfo MakeGear(ushort id, string itemId, float cold = 1f, float damage = 1f, float toxin = 1f,
        float compaction = 1f, float hitWear = 0f, float coldWear = 0f, int uiUnlock = -1, float camDist = 0f, float camFov = 0f)
    {
        var info = ScriptableObject.CreateInstance<ObjectInfo>();
        info.EditorAssignId(id);
        var item = ScriptableObject.CreateInstance<InventoryItemInfo>();
        item.ConfigureForTests(itemId, stack: 1, placeable: true);
        info.ConfigurePlacementForTests(item);
        info.EditorAssignEquipment(cold, damage, toxin, compaction, hitWear, coldWear, uiUnlock, camDist, camFov);
        return info;
    }

    private static PlayerBody NewBody(out StatsComponent stats)
    {
        stats = new StatsComponent();
        stats.FillComponent(100f, 100f);
        var body = new PlayerBody();
        var genes = GeneticParameters.Neutral;
        body.Configure(in genes, SimulationRules.Frame.JuvenileTime, 0u, stats, new MortalityComponent(stats), null, SimulationRules.Active);
        return body;
    }

    [Test]
    public void ColdDrainToxinCompactionAndDamageUseSharedFormulas()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var worn = new[] { new HeldThing(_cloak, ItemQuality.Sound), new HeldThing(_hood, ItemQuality.Sound), new HeldThing(_boots, ItemQuality.Sound) };
        EquipmentLoadout loadout = EquipmentLoadout.Combine(worn);

        float bareDrain = CreatureCore.EnvironmentDrainMul(0f, true, 0f, true, in r, false, 0f, 1f);
        float gearedDrain = CreatureCore.EnvironmentDrainMul(0f, true, 0f, true, in r, false, 0f, 1f, loadout.ColdDrainMul);
        Assert.AreEqual(bareDrain * 0.72f * 0.85f * 0.90f, gearedDrain, 1e-4f);

        float bareToxin = CreatureCore.ToxinCost(2f, in r);
        float gearedToxin = CreatureCore.ToxinCost(2f, in r, loadout.ToxinMul);
        Assert.AreEqual(bareToxin * 0.70f, gearedToxin, 1e-4f);

        Assert.AreEqual(0.65f, CreatureCore.CompactionSpeedPenalty(1f, loadout.CompactionPenaltyMul), 1e-4f);

        float bareDamage = CreatureCore.MitigateDamage(20f);
        float gearedDamage = CreatureCore.MitigateDamage(20f, loadout.DamageMul);
        Assert.AreEqual(bareDamage * 0.80f * 0.90f, gearedDamage, 1e-4f);

        // Player and agent receive identical mitigation math.
        PlayerBody body = NewBody(out StatsComponent pStats);
        body.SetEquipment(worn);
        float dealt = body.TakeHit(20f, null, false, in r);
        Assert.AreEqual(gearedDamage, dealt, 1e-4f);
        Assert.AreEqual(100f - dealt, pStats.Hp, 1e-4f);
    }

    [Test]
    public void FlawedGearGivesLessEffectAndBreaksSoonerThanSoundGear()
    {
        // Defect 1 = low hardness (maps to Effect channel when WearChannels includes Effect).
        var sound = new HeldThing(_cloak, ItemQuality.Sound);
        var flawedEffect = new HeldThing(_cloak, new ItemQuality(50, 1));
        var soundLoadout = EquipmentLoadout.Combine(new[] { sound });
        var flawedLoadout = EquipmentLoadout.Combine(new[] { flawedEffect });
        Assert.Less(soundLoadout.ColdDrainMul, flawedLoadout.ColdDrainMul, "flawed cloak insulates less than sound cloak");

        // Low binding (defect 3) hits Life channel: flawed cloak breaks at a higher roll than sound cloak.
        var flawedLife = new HeldThing(_cloak, new ItemQuality(50, 3));
        Assert.IsFalse(EquipmentLoadout.HitBreaks(in sound, 0.20f));
        Assert.IsTrue(EquipmentLoadout.HitBreaks(in flawedLife, 0.20f));

        Assert.IsFalse(EquipmentLoadout.ColdBreaks(in sound, 1f, 0.08f));
        Assert.IsTrue(EquipmentLoadout.ColdBreaks(in flawedLife, 1f, 0.08f));
    }

    [Test]
    public void BreakingArtifactRevokesWeatherAvailabilityAndCameraOptics()
    {
        var uiState = new UiElementState(new FakeStore());
        var cam = SimulationRules.CameraSettings;
        var baseFov = cam.EffectiveFov(0f);
        var baseMax = cam.EffectiveDistanceMax(0f);

        // Unequipped: weather indicator withheld, camera at defaults.
        ArtifactGating.Reset(uiState, in cam, out float fov, out float distMax);
        Assert.IsFalse(uiState.IsAvailable(UiElement.WeatherIndicator));
        Assert.IsFalse(uiState.IsOn(UiElement.WeatherIndicator));
        Assert.AreEqual(baseFov, fov, 1e-4f);
        Assert.AreEqual(baseMax, distMax, 1e-4f);

        // Equip binoculars + barometer.
        PlayerBody body = NewBody(out _);
        ObjectInfo brokenInfo = null;
        ItemQuality brokenQuality = default;
        body.BindEquipmentBreak((info, q) => { brokenInfo = info; brokenQuality = q; });
        body.SetEquipment(new[] { new HeldThing(_binoculars, ItemQuality.Sound), new HeldThing(_barometer, ItemQuality.Sound) });

        ArtifactGating.Sync(in body.Equipment, uiState, in cam, out fov, out distMax);
        Assert.IsTrue(uiState.IsAvailable(UiElement.WeatherIndicator));
        Assert.IsTrue(uiState.IsOn(UiElement.WeatherIndicator));
        Assert.AreEqual(cam.EffectiveFov(-10f), fov, 1e-4f);
        Assert.GreaterOrEqual(fov, cam.CameraFovMin);
        Assert.LessOrEqual(fov, cam.CameraFovMax);
        Assert.GreaterOrEqual(distMax, cam.CameraDistanceMin);
        Assert.LessOrEqual(distMax, cam.CameraDistanceMax);

        // Barometer breaks on a hit (roll = 0.1 < wearPerHit = 0.5).
        body.WearEquipmentOnHit(() => 0.1f);
        Assert.AreSame(_barometer, brokenInfo);
        Assert.AreEqual(ItemQuality.Sound, brokenQuality);
        ArtifactGating.Sync(in body.Equipment, uiState, in cam, out fov, out distMax);
        Assert.IsFalse(uiState.IsAvailable(UiElement.WeatherIndicator));
        Assert.IsFalse(uiState.IsOn(UiElement.WeatherIndicator));
        Assert.AreEqual(cam.EffectiveFov(-10f), fov, 1e-4f, "binoculars remain active until removed");

        // Unequip binoculars restores default optics.
        body.SetEquipment(System.ReadOnlySpan<HeldThing>.Empty);
        ArtifactGating.Sync(in body.Equipment, uiState, in cam, out fov, out distMax);
        Assert.AreEqual(baseFov, fov, 1e-4f);
        Assert.AreEqual(baseMax, distMax, 1e-4f);
    }

    [Test]
    public void ExtremeOpticsDeltasClampToCameraBoundsAndEmptyWeatherIsNotReady()
    {
        var cam = SimulationRules.CameraSettings;
        var extreme = MakeGear(106, "ExtremeOptics", camDist: 999f, camFov: -999f);
        try
        {
            var loadout = EquipmentLoadout.Combine(new[] { new HeldThing(extreme, ItemQuality.Sound) });
            var uiState = new UiElementState(new FakeStore());
            ArtifactGating.Sync(in loadout, uiState, in cam, out float fov, out float distMax);
            Assert.AreEqual(cam.EffectiveFov(-cam.CameraOpticsMaxDelta), fov, 1e-4f);
            Assert.GreaterOrEqual(fov, cam.CameraFovMin);
            Assert.LessOrEqual(fov, cam.CameraFovMax);
            Assert.LessOrEqual(distMax, cam.CameraDistanceMax);
            Assert.GreaterOrEqual(distMax, cam.CameraDistanceMin);

            WeatherReading reading = WeatherReading.Sample(null, float2.zero);
            Assert.IsFalse(reading.Ready);
            Assert.AreEqual("--", reading.Format());
        }
        finally
        {
            Object.DestroyImmediate(extreme.InventoryItemInfo);
            Object.DestroyImmediate(extreme);
        }
    }
}
