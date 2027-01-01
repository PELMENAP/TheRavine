using System;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using TheRavine.Generator;

[Category("Core")]
public class AirFieldTests
{
    private const int Side = 32;
    private const int WeatherSide = 64;
    private const float Texel = 56f;

    // A window centred near the world origin with still clouds, stepped until the wind settles.
    private sealed class Sky : IDisposable
    {
        public readonly AirField Field = new(Side);
        private NativeArray<float2> _position;
        private NativeArray<float> _radius, _moisture, _charge, _age, _life;
        private NativeArray<float4> _map;
        private NativeArray<int2> _keys;
        private int _count;

        public Sky()
        {
            _position = new NativeArray<float2>(32, Allocator.Persistent);
            _radius = new NativeArray<float>(32, Allocator.Persistent);
            _moisture = new NativeArray<float>(32, Allocator.Persistent);
            _charge = new NativeArray<float>(32, Allocator.Persistent);
            _age = new NativeArray<float>(32, Allocator.Persistent);
            _life = new NativeArray<float>(32, Allocator.Persistent);
            _map = new NativeArray<float4>(WeatherSide * WeatherSide, Allocator.Persistent);
            _keys = new NativeArray<int2>(WeatherSide * WeatherSide, Allocator.Persistent);
            for (int i = 0; i < _keys.Length; i++) _keys[i] = new int2(int.MinValue, int.MinValue);
        }

        public void Cloud(float2 position, float radius, float moisture, float charge, float share)
        {
            int i = _count++;
            _position[i] = position;
            _radius[i] = radius;
            _moisture[i] = moisture;
            _charge[i] = charge;
            _age[i] = share * 100f;
            _life[i] = 100f;
        }

        public void Run(int steps, float chill)
        {
            var cells = new AirCells
            {
                Position = _position, Radius = _radius, Moisture = _moisture, Charge = _charge, Age = _age, Life = _life, Count = _count
            };
            var clock = new AirClock { Dt = 0.5f, DayScale = 1f, Chill = chill };
            for (int i = 0; i < steps; i++)
                Field.Step(int2.zero, in cells, in clock, new WeatherRules().Air, _map, _keys, WeatherSide, Texel, 0);
        }

        public void Dispose()
        {
            Field.Dispose();
            _position.Dispose();
            _radius.Dispose();
            _moisture.Dispose();
            _charge.Dispose();
            _age.Dispose();
            _life.Dispose();
            _map.Dispose();
            _keys.Dispose();
        }
    }

    [Test]
    public void TheWindBlowsFromACloudAndIsStrongestAtItsEdge()
    {
        using var sky = new Sky();
        sky.Cloud(float2.zero, 800f, 0.9f, 0f, 0.6f);
        sky.Run(60, 0f);

        AirGrid air = sky.Field.Grid;
        Assert.Greater(air.At(new float2(700f, 0f)).x, 0.1f);
        Assert.Less(air.At(new float2(-700f, 0f)).x, -0.1f);
        Assert.Greater(air.At(new float2(0f, 700f)).y, 0.1f);
        Assert.Less(math.length(air.At(new float2(100f, 0f))), math.length(air.At(new float2(700f, 0f))));
        Assert.Less(math.length(air.At(new float2(1700f, 0f))), math.length(air.At(new float2(700f, 0f))));
        Assert.Greater(sky.Field.PressureAt(float2.zero), sky.Field.PressureAt(new float2(1500f, 0f)));
    }

    [Test]
    public void AnOvercastSkyHasNoGusts()
    {
        using var sky = new Sky();
        for (int z = 0; z < 5; z++)
        for (int x = 0; x < 5; x++)
            sky.Cloud(new float2(x - 2, z - 2) * 1000f, 1100f, 1f, 1f, 0.6f);
        sky.Run(60, 0f);

        AirGrid air = sky.Field.Grid;
        for (float x = -1500f; x <= 1500f; x += 500f)
            Assert.Less(math.length(air.At(new float2(x, 300f))), 0.05f);
    }

    [Test]
    public void AGrowingChargedCloudGathersAirAndSpinsItUp()
    {
        using var sky = new Sky();
        sky.Cloud(float2.zero, 900f, 0.8f, 1f, 0.25f);
        sky.Run(60, 0f);

        Assert.Less(sky.Field.Grid.At(new float2(300f, 0f)).x, 0f);
        Assert.Greater(sky.Field.Grid.At(new float2(300f, 0f)).y, 0f);
        float4 birth = sky.Field.Tracks[AirMath.MaxTornadoes];
        Assert.Greater(birth.z, 0f);
        Assert.Less(math.length(birth.xy), AirField.Spacing * 2f);
    }

    [Test]
    public void ARainCloudBearsNoTornado()
    {
        using var sky = new Sky();
        sky.Cloud(float2.zero, 900f, 1f, 0f, 0.6f);
        sky.Run(200, 0f);
        Assert.AreEqual(0f, sky.Field.Tracks[AirMath.MaxTornadoes].z);
    }

    [Test]
    public void FogComesOnAClearNightAndStaysThinUnderClouds()
    {
        var r = new WeatherRules();
        float clear = 0f, cloudy = 0f, windy = 0f;
        float open = AirMath.Saturation(r.saturationWarm, r.saturationCold, 1f, 0f, r.cloudBlanket);
        float covered = AirMath.Saturation(r.saturationWarm, r.saturationCold, 1f, 1f, r.cloudBlanket);
        for (int i = 0; i < 400; i++)
        {
            clear = Fog(clear, open, 1f, 0.3f, r);
            cloudy = Fog(cloudy, covered, 1f, 0.3f, r);
            windy = Fog(windy, open, 1f, 1.5f, r);
        }
        Assert.Greater(clear, 0.2f);
        Assert.AreEqual(0f, cloudy, 1e-4f);
        Assert.Less(windy, clear);

        float day = clear;
        for (int i = 0; i < 400; i++) day = Fog(day, r.saturationWarm, 0f, 0.3f, r);
        Assert.Less(day, 0.01f);
    }

    private static float Fog(float fog, float saturation, float chill, float wind, WeatherRules r)
        => AirMath.FogStep(fog, 0.7f, saturation, chill, wind, 0.5f, r.fogGrow, r.fogBurn, r.fogCalm, r.fogWindLoss, r.fogDryLoss);

    [Test]
    public void AFastVortexHarmsAlongItsWholePathButForAShorterTime()
    {
        float still = AirMath.VortexDamage(float2.zero, float2.zero, float2.zero, 50f, 20f, 0.5f);
        Assert.AreEqual(10f, still, 1e-4f);
        float passed = AirMath.VortexDamage(new float2(200f, 0f), float2.zero, new float2(400f, 0f), 50f, 20f, 0.5f);
        Assert.AreEqual(2.5f, passed, 1e-3f);
        Assert.AreEqual(0f, AirMath.VortexDamage(new float2(200f, 60f), float2.zero, new float2(400f, 0f), 50f, 20f, 0.5f), 1e-6f);
    }

    [Test]
    public void TheVortexTurnsAndDrawsIn()
    {
        float2 wind = AirMath.Vortex(new float2(25f, 0f), 25f, 3f);
        Assert.Less(wind.x, 0f);
        Assert.Greater(wind.y, 0f);
        Assert.AreEqual(0f, math.length(AirMath.Vortex(new float2(25f * AirMath.VortexReach, 0f), 25f, 3f)), 1e-6f);
    }

    [Test]
    public void ABentCloudDoesNotJumpBetweenSteps()
    {
        var before = new NativeArray<float2>(16, Allocator.Temp);
        var now = new NativeArray<float2>(16, Allocator.Temp);
        for (int i = 0; i < 16; i++)
        {
            before[i] = new float2(0.2f, 0f);
            now[i] = new float2(0.4f, 0.1f);
        }
        AirGrid Grid(NativeArray<float2> flow) => new() { Flow = flow, Origin = float2.zero, InvSpacing = 0.01f, Side = 4 };

        float2 travel = new float2(5f, 0f);
        float2 at = new float2(200f, 200f);
        var bend = new CloudBend { Before = Grid(before), Now = Grid(now), Travel = travel, Drift = travel, Distance = 500f, Step = 0.5f, Since = 0.5f };
        var next = new CloudBend { Before = Grid(now), Now = Grid(before), Travel = travel, Drift = float2.zero, Distance = 500f, Step = 0.5f, Since = 0f };
        float2 end = bend.At(at + travel, out _);
        float2 start = next.At(at + travel, out _);
        Assert.AreEqual(0f, math.distance(end, start), 1e-2f);
    }
}
