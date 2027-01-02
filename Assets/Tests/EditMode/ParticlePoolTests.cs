using System.Reflection;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.Generator;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

[Category("Core")]
public class ParticlePoolTests
{
    private static ParticleSimParams BaseLeaves(float flutterStrength = 0f, float viewDistance = 200f)
    {
        ParticleSimParams p = ParticleSimParams.DefaultLeaves();
        p.FlutterStrength = flutterStrength;
        p.ViewDistanceSq = viewDistance * viewDistance;
        p.MaxSpawnPerEmitterStep = 32;
        return p;
    }

    private static float3 AveragePosition(ParticlePool pool)
    {
        int n = pool.AliveCount;
        float3 sum = float3.zero;
        for (int i = 0; i < n; i++) sum += pool.GetPosition(i);
        return n > 0 ? sum / n : float3.zero;
    }

    [Test]
    public void ParticlesSpawnAgeAndExpireWithAccurateEmitterCounts()
    {
        var p = BaseLeaves();
        p.LifetimeRange = new float2(1f, 1f);

        using var pool = new ParticlePool(64, in p, 4);
        using var windMap = new NativeArray<float2>(1, Allocator.Persistent);
        WindSampler wind = WindField.Constant(float2.zero, 0f, 0f, windMap);

        int h = pool.RegisterEmitter(new float3(0f, 10f, 0f), new float3(2f, 2f, 2f), 10f, 5);
        pool.Step(0.5f, 0.5f, float3.zero, float2.zero, in wind);
        Assert.AreEqual(5, pool.AliveCount);
        Assert.AreEqual(5f, pool.GetEmitterAlive(h));
        for (int i = 0; i < pool.AliveCount; i++)
        {
            float4 particle = pool.GpuData[i].PosSize;
            Assert.IsTrue(math.all(pool.BoundsMin <= particle.xyz - math.abs(particle.w)));
            Assert.IsTrue(math.all(pool.BoundsMax >= particle.xyz + math.abs(particle.w)));
        }

        pool.SetEmitterEmission(h, 0f, 5);
        pool.Step(0.6f, 1.1f, float3.zero, float2.zero, in wind);
        Assert.AreEqual(5, pool.AliveCount);
        pool.Step(0.5f, 1.6f, float3.zero, float2.zero, in wind);
        Assert.AreEqual(0, pool.AliveCount);
        Assert.AreEqual(0f, pool.GetEmitterAlive(h));
    }

    [Test]
    public void FallDirectionFollowsWindDirection()
    {
        var p = BaseLeaves(flutterStrength: 0f);
        p.LifetimeRange = new float2(10f, 10f);

        using var poolEast = new ParticlePool(64, in p, 4);
        using var poolNorth = new ParticlePool(64, in p, 4);
        using var poolCalm = new ParticlePool(64, in p, 4);
        using var windMap = new NativeArray<float2>(1, Allocator.Persistent);

        WindSampler east = WindField.Constant(new float2(1f, 0f), 4f, 0f, windMap);
        WindSampler north = WindField.Constant(new float2(0f, 1f), 4f, 0f, windMap);
        WindSampler calm = WindField.Constant(float2.zero, 0f, 0f, windMap);

        poolEast.RegisterEmitter(new float3(0f, 20f, 0f), float3.zero, 20f, 10, seed: 42u);
        poolNorth.RegisterEmitter(new float3(0f, 20f, 0f), float3.zero, 20f, 10, seed: 42u);
        poolCalm.RegisterEmitter(new float3(0f, 20f, 0f), float3.zero, 20f, 10, seed: 42u);

        for (int i = 0; i < 60; i++)
        {
            float t = i * 0.05f;
            poolEast.Step(0.05f, t, float3.zero, float2.zero, in east);
            poolNorth.Step(0.05f, t, float3.zero, float2.zero, in north);
            poolCalm.Step(0.05f, t, float3.zero, float2.zero, in calm);
        }

        float3 avgEast = AveragePosition(poolEast);
        float3 avgNorth = AveragePosition(poolNorth);
        float3 avgCalm = AveragePosition(poolCalm);

        Assert.Greater(avgEast.x, 3f, "East wind should drift leaves along +X");
        Assert.Less(math.abs(avgEast.z), 0.01f, "Pure east wind should not drift along Z");
        Assert.Less(avgEast.y, 20f, "Leaves must still fall downward");

        Assert.Greater(avgNorth.z, 3f, "North wind should drift leaves along +Z");
        Assert.Less(math.abs(avgNorth.x), 0.01f, "Pure north wind should not drift along X");

        Assert.Less(math.abs(avgCalm.x), 0.01f, "Calm wind should fall straight down");
        Assert.Less(math.abs(avgCalm.z), 0.01f, "Calm wind should fall straight down");
        Assert.Less(avgCalm.y, 20f);
    }

    [Test]
    public void ChangingWindMidFlightSmoothlyTurnsVelocityWithoutTeleporting()
    {
        var p = BaseLeaves(flutterStrength: 0f);
        using var pool = new ParticlePool(32, in p, 4);
        using var windMap = new NativeArray<float2>(1, Allocator.Persistent);

        WindSampler east = WindField.Constant(new float2(1f, 0f), 4f, 0f, windMap);
        WindSampler west = WindField.Constant(new float2(-1f, 0f), 4f, 0f, windMap);

        int h = pool.RegisterEmitter(new float3(0f, 20f, 0f), float3.zero, 20f, 1, seed: 7u);
        pool.Step(0.05f, 0.05f, float3.zero, float2.zero, in east);
        pool.SetEmitterEmission(h, 0f, 1);

        for (int i = 0; i < 40; i++)
            pool.Step(0.05f, 0.05f * (i + 2), float3.zero, float2.zero, in east);

        float3 posBefore = pool.GetPosition(0);
        float3 velBefore = pool.GetVelocity(0);
        Assert.Greater(velBefore.x, 1f);

        pool.Step(0.05f, 3f, float3.zero, float2.zero, in west);
        float3 posAfterOneStep = pool.GetPosition(0);
        Assert.Less(math.distance(posBefore, posAfterOneStep), 1f);

        for (int i = 0; i < 60; i++)
            pool.Step(0.05f, 3f + 0.05f * (i + 1), float3.zero, float2.zero, in west);

        Assert.Less(pool.GetVelocity(0).x, -1f, "Velocity should smoothly reverse into the new west wind");
    }

    [Test]
    public void EmittersOutsideViewDistanceDoNotSpawn()
    {
        var p = BaseLeaves(viewDistance: 50f);
        using var pool = new ParticlePool(32, in p, 4);
        using var windMap = new NativeArray<float2>(1, Allocator.Persistent);
        WindSampler calm = WindField.Constant(float2.zero, 0f, 0f, windMap);

        pool.RegisterEmitter(new float3(200f, 10f, 0f), new float3(5f, 5f, 5f), 20f, 10);
        pool.Step(0.5f, 0.5f, float3.zero, float2.zero, in calm);
        Assert.AreEqual(0, pool.AliveCount);

        pool.Step(0.5f, 1.0f, new float3(200f, 10f, 0f), float2.zero, in calm);
        Assert.Greater(pool.AliveCount, 0);
    }

    [Test]
    public void UnregisterAndHandleReuseDoNotCorruptCounts()
    {
        var p = BaseLeaves();
        p.LifetimeRange = new float2(0.5f, 0.5f);

        using var pool = new ParticlePool(64, in p, 2);
        using var windMap = new NativeArray<float2>(1, Allocator.Persistent);
        WindSampler calm = WindField.Constant(float2.zero, 0f, 0f, windMap);

        int h0 = pool.RegisterEmitter(float3.zero, float3.zero, 20f, 5, seed: 1u);
        int h1 = pool.RegisterEmitter(new float3(5f, 0f, 0f), float3.zero, 20f, 5, seed: 2u);
        int h2 = pool.RegisterEmitter(new float3(10f, 0f, 0f), float3.zero, 20f, 5, seed: 3u);
        Assert.AreEqual(3, pool.EmitterCount);

        pool.Step(0.25f, 0.25f, float3.zero, float2.zero, in calm);
        Assert.AreEqual(15, pool.AliveCount);

        pool.UnregisterEmitter(h1);
        Assert.AreEqual(2, pool.EmitterCount);
        int hReused = pool.RegisterEmitter(new float3(15f, 0f, 0f), float3.zero, 0f, 5, seed: 4u);
        Assert.AreEqual(h1, hReused);
        Assert.AreEqual(0f, pool.GetEmitterAlive(hReused));

        pool.SetEmitterEmission(h0, 0f, 5);
        pool.SetEmitterEmission(h2, 0f, 5);
        pool.Step(0.6f, 0.85f, float3.zero, float2.zero, in calm);
        Assert.AreEqual(0, pool.AliveCount);
        Assert.AreEqual(0f, pool.GetEmitterAlive(hReused));
    }

    [Test]
    public void SizeCurveLutMatchesAnimationCurve()
    {
        var curve = new AnimationCurve(
            new Keyframe(0f, 0.6583252f, 0f, 0f),
            new Keyframe(0.4376526f, 1f, 2f, 2f),
            new Keyframe(0.95944214f, 0.6312866f, 0f, 0f));
        SizeCurveLut lut = SizeCurveLut.FromCurve(curve);

        Assert.AreEqual(curve.Evaluate(0f), lut.Evaluate(0f), 0.02f);
        Assert.AreEqual(curve.Evaluate(0.44f), lut.Evaluate(0.44f), 0.04f);
        Assert.AreEqual(curve.Evaluate(1f), lut.Evaluate(1f), 0.02f);
    }

    [Test]
    public void BurstStepMatchesNaiveReference()
    {
        var p = BaseLeaves(flutterStrength: 0.45f);
        using var fast = new ParticlePool(64, in p, 8);
        using var naive = new ParticlePool(64, in p, 8);
        using var windMap = new NativeArray<float2>(1, Allocator.Persistent);
        WindSampler wind = WindField.Constant(new float2(0.8f, -0.6f), 3.2f, 0f, windMap);

        fast.RegisterEmitter(new float3(2f, 15f, -3f), new float3(8f, 12f, 8f), 10f, 20, seed: 12345u);
        naive.RegisterEmitter(new float3(2f, 15f, -3f), new float3(8f, 12f, 8f), 10f, 20, seed: 12345u);

        for (int i = 0; i < 40; i++)
        {
            float t = i * 0.05f;
            fast.Step(0.05f, t, float3.zero, new float2(0.5f, 0.2f), in wind);
            naive.StepNaiveReference(0.05f, t, float3.zero, new float2(0.5f, 0.2f), in wind);
        }

        Assert.AreEqual(naive.AliveCount, fast.AliveCount);
        Assert.AreEqual(naive.VisibleCount, fast.VisibleCount);
        for (int i = 0; i < fast.AliveCount; i++)
        {
            Assert.Less(math.distance(naive.GetPosition(i), fast.GetPosition(i)), 0.01f);
            Assert.Less(math.distance(naive.GetVelocity(i), fast.GetVelocity(i)), 0.01f);
            Assert.AreEqual(naive.GetAge(i), fast.GetAge(i), 1e-4f);
        }

        var view = Frustum6.FromPerspective(float3.zero, new float3(0f, 0f, 1f), new float3(1f, 0f, 0f), new float3(0f, 1f, 0f), 70f, 1.5f, 1f, 200f);
        fast.Step(0.05f, 2.05f, float3.zero, new float2(0.5f, 0.2f), in wind, in view, 1.5f);
        naive.StepNaiveReference(0.05f, 2.05f, float3.zero, new float2(0.5f, 0.2f), in wind, in view, 1.5f);
        Assert.AreEqual(naive.VisibleCount, fast.VisibleCount);
    }

    [Test]
    public void VisibleAndBehindCameraEmittersSimulateWhileOnlyVisibleGoToGpu()
    {
        var p = BaseLeaves(flutterStrength: 0f, viewDistance: 200f);
        p.LifetimeRange = new float2(5f, 5f);

        using var pool = new ParticlePool(64, in p, 4);
        using var windMap = new NativeArray<float2>(1, Allocator.Persistent);
        WindSampler calm = WindField.Constant(float2.zero, 0f, 0f, windMap);
        Frustum6 frustum = Frustum6.FromPerspective(float3.zero, new float3(0f, 0f, 1f),
            new float3(1f, 0f, 0f), new float3(0f, 1f, 0f), 70f, 1.5f, 1f, 300f);

        int front = pool.RegisterEmitter(new float3(0f, 10f, 30f), float3.zero, 20f, 5, seed: 11u);
        int back = pool.RegisterEmitter(new float3(0f, 10f, -30f), float3.zero, 20f, 5, seed: 22u);

        pool.Step(0.5f, 0.5f, float3.zero, float2.zero, in calm, in frustum, 1.5f);
        Assert.AreEqual(10, pool.AliveCount);
        Assert.AreEqual(5f, pool.GetEmitterAlive(front));
        Assert.AreEqual(5f, pool.GetEmitterAlive(back));
        Assert.AreEqual(5, pool.VisibleCount);
        Assert.Greater(pool.BoundsMin.z, 0f);
        for (int i = 0; i < pool.VisibleCount; i++)
            Assert.Greater(pool.GpuData[i].PosSize.z, 0f);

        pool.SetEmitterEmission(front, 0f, 5);
        pool.SetEmitterEmission(back, 0f, 5);
        pool.Step(0.5f, 1.0f, float3.zero, float2.zero, in calm, in frustum, 1.5f);
        Assert.AreEqual(10, pool.AliveCount);
        Assert.AreEqual(5, pool.VisibleCount);
        for (int i = 0; i < pool.AliveCount; i++)
        {
            Assert.Greater(pool.GetAge(i), 0.4f);
            Assert.Less(pool.GetPosition(i).y, 10f);
        }
    }

    [Test]
    public void AliveParticlesBeyondViewDistanceAreExcludedWithoutDespawning()
    {
        var p = BaseLeaves(flutterStrength: 0f, viewDistance: 40f);
        p.LifetimeRange = new float2(5f, 5f);

        using var pool = new ParticlePool(32, in p, 4);
        using var windMap = new NativeArray<float2>(1, Allocator.Persistent);
        WindSampler calm = WindField.Constant(float2.zero, 0f, 0f, windMap);
        Frustum6 nearView = Frustum6.FromPerspective(float3.zero, new float3(0f, 0f, 1f),
            new float3(1f, 0f, 0f), new float3(0f, 1f, 0f), 70f, 1.5f, 1f, 500f);

        int h = pool.RegisterEmitter(new float3(0f, 0f, 20f), float3.zero, 20f, 5, seed: 33u);
        pool.Step(0.5f, 0.5f, float3.zero, float2.zero, in calm, in nearView, 1.5f);
        Assert.AreEqual(5, pool.AliveCount);
        Assert.AreEqual(5, pool.VisibleCount);

        pool.SetEmitterEmission(h, 0f, 5);
        float3 farEye = new(0f, 0f, -50f);
        Frustum6 farView = Frustum6.FromPerspective(farEye, new float3(0f, 0f, 1f),
            new float3(1f, 0f, 0f), new float3(0f, 1f, 0f), 70f, 1.5f, 1f, 500f);
        pool.Step(0.1f, 0.6f, farEye, float2.zero, in calm, in farView, 1.5f);
        Assert.AreEqual(5, pool.AliveCount);
        Assert.AreEqual(0, pool.VisibleCount);

        pool.Step(0.1f, 0.7f, float3.zero, float2.zero, in calm, in nearView, 1.5f);
        Assert.AreEqual(5, pool.AliveCount);
        Assert.AreEqual(5, pool.VisibleCount);
    }

    [Test]
    [Category("Performance")]
    public void SteadyStateStepAllocatesNothing()
    {
        var p = BaseLeaves(flutterStrength: 0.45f, viewDistance: 500f);
        using var pool = new ParticlePool(2048, in p, 128);
        using var windMap = new NativeArray<float2>(1, Allocator.Persistent);
        WindSampler wind = WindField.Constant(new float2(1f, 0.4f), 2.5f, 0f, windMap);

        for (int i = 0; i < 100; i++)
            pool.RegisterEmitter(new float3(i * 4f, 20f, 0f), new float3(10f, 20f, 10f), 5f, 20, seed: (uint)(i + 1));

        for (int i = 0; i < 30; i++)
            pool.Step(0.05f, i * 0.05f, float3.zero, float2.zero, in wind);

        float time = 2f;
        AllocationAssert.Zero(() =>
        {
            pool.Step(0.016f, time, float3.zero, float2.zero, in wind);
            time += 0.016f;
        }, 64, "ParticlePool.Step");
    }

    [Test]
    public void HandlesEmptyPoolZeroDeltaAndCapacityCap()
    {
        var p = BaseLeaves();
        using var pool = new ParticlePool(16, in p, 2);
        using var windMap = new NativeArray<float2>(1, Allocator.Persistent);
        WindSampler wind = WindField.Constant(float2.zero, 0f, 0f, windMap);

        pool.Step(0.016f, 0f, float3.zero, float2.zero, in wind);
        Assert.AreEqual(0, pool.AliveCount);

        pool.RegisterEmitter(float3.zero, float3.zero, 100f, 100);
        pool.Step(0f, 0f, float3.zero, float2.zero, in wind);
        Assert.AreEqual(0, pool.AliveCount);

        pool.Step(1f, 1f, float3.zero, float2.zero, in wind);
        Assert.AreEqual(16, pool.AliveCount);
    }

    [Test]
    public void EmitterOverridesLifetimeAndMotionIndependently()
    {
        var p = BaseLeaves(flutterStrength: 0f);
        p.LifetimeRange = new float2(0.4f, 0.4f);

        using var pool = new ParticlePool(32, in p, 4);
        using var windMap = new NativeArray<float2>(1, Allocator.Persistent);
        WindSampler calm = WindField.Constant(float2.zero, 0f, 0f, windMap);

        int defaultEmitter = pool.RegisterEmitter(new float3(0f, 20f, 0f), float3.zero, 20f, 1, seed: 1u);
        int customEmitter = pool.RegisterEmitter(new float3(10f, 20f, 0f), float3.zero, 20f, 1, seed: 2u);
        pool.SetEmitterOverrides(customEmitter, new EmitterOverrides
        {
            OverrideLifetime = 1,
            OverrideMotion = 1,
            LifetimeRange = new float2(5f, 5f),
            BaseForce = new float3(0f, -4f, 0f),
            InitialVelocity = new float3(0f, -1f, 0f),
            Drag = 1f,
            WindInfluence = 0f
        });

        pool.Step(0.05f, 0.05f, float3.zero, float2.zero, in calm);
        pool.SetEmitterEmission(defaultEmitter, 0f, 1);
        pool.SetEmitterEmission(customEmitter, 0f, 1);
        Assert.AreEqual(2, pool.AliveCount);

        for (int i = 0; i < 20; i++)
            pool.Step(0.05f, 0.05f * (i + 2), float3.zero, float2.zero, in calm);

        Assert.AreEqual(0f, pool.GetEmitterAlive(defaultEmitter));
        Assert.AreEqual(1f, pool.GetEmitterAlive(customEmitter));
        Assert.Less(pool.GetPosition(0).y, 18f);
    }

    [Test]
    public void ParticleServiceOnApplicationQuitDisposesChannelsAndPools()
    {
        const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;
        const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;

        var resetStatic = typeof(ParticleService).GetMethod("ResetStatic", PrivateStatic);
        var onQuit = typeof(ParticleService).GetMethod("OnApplicationQuit", PrivateInstance);
        Assert.IsNotNull(resetStatic);
        Assert.IsNotNull(onQuit);

        resetStatic.Invoke(null, null);
        ParticleService service = ParticleService.GetOrCreate();
        Assert.IsNotNull(service);

        var preset = ScriptableObject.CreateInstance<ParticlePreset>();
        preset.poolCapacity = 32;
        try
        {
            int handle = service.Register(preset, float3.zero, Vector3.one, 1f, 4, null, out int channelKey);
            Assert.GreaterOrEqual(handle, 0);
            Assert.GreaterOrEqual(channelKey, 0);
            Assert.AreEqual(1, service.ChannelCount);
            Assert.AreEqual(1, service.TotalEmitterCount);

            onQuit.Invoke(service, null);

            Assert.AreEqual(0, service.ChannelCount);
            Assert.AreEqual(0, service.TotalEmitterCount);
            Assert.IsNull(ParticleService.Instance);
            Assert.IsNull(ParticleService.GetOrCreate());
        }
        finally
        {
            if (service != null) Object.DestroyImmediate(service.gameObject);
            Object.DestroyImmediate(preset);
            resetStatic.Invoke(null, null);
        }
    }
}
