using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.EntityControl;
using TheRavine.Generator;
using TheRavine.SFX.Audio;
using TheRavine.Extensions;
using TheRavine.SFX.AmbientSounds;

[Category("Core")]
public class SoundIntakeTests
{
    [Test]
    public void ImmersionGaspAndRecoveryShareOneCadence()
    {
        var b = new WorldContactAudio.Breathing();
        bool StepBreath(float dt, bool wet, bool alive, float stamina, out bool gasp)
            => b.Step(dt, alive, wet, stamina, 1, false, false, true, 2, 8, out gasp);
        Assert.False(StepBreath(1, true, true, 1, out _));
        StepBreath(0.1f, false, true, 1, out bool brief);
        Assert.False(brief);
        Assert.False(StepBreath(3, true, true, 1, out _));
        Assert.True(StepBreath(0.1f, false, true, 1, out bool gasp));
        Assert.True(gasp);
        Assert.False(StepBreath(0.1f, false, true, 0, out gasp));
        Assert.False(gasp);
        float exhausted = b.Gain;
        Assert.Greater(exhausted, 0f);
        Assert.False(StepBreath(0.1f, false, true, 0.5f, out gasp));
        Assert.Less(b.Gain, exhausted);
        Assert.Greater(b.Gain, 0f);
        Assert.False(StepBreath(9, false, true, 1, out _));
        Assert.Zero(b.Gain);
        Assert.False(StepBreath(1, false, false, 0, out _));
        Assert.Zero(b.Gain);
    }

    private static SoundRequest Step(float x) => SoundRequest.Create(SoundCue.Footstep, new Vector3(x, 0f, 0f), 1f);

    private static SoundCandidate Candidate(float score, long cell, int family = 1, int level = 0)
        => new SoundCandidate { Score = score, Cell = cell, Family = family, Level = level };

    private static AudioClip Clip() => AudioClip.Create("t", 64, 1, 8000, false);

    [Test]
    public void ThunderArrivesAfterTheFlashAndScalesWithDistance()
    {
        Assert.Greater(ThunderPlayback.DelayFor(0f), 0d);
        Assert.AreEqual(1d, ThunderPlayback.DelayFor(343f), 0.001d);
        Assert.AreEqual(3d, ThunderPlayback.DelayFor(1029f), 0.001d);
    }

    [Test]
    public void AdjacentChunkUsesTheCrackForGroundStrikes()
    {
        var listener = new Vector3(-127f, 0f, -127f);
        var adjacent = new Vector3(120f, 0f, 120f);
        var farther = new Vector3(130f, 0f, 120f);
        Assert.IsTrue(ThunderPlayback.IsCloseStrike(adjacent, listener, 165f, true, 128));
        Assert.IsFalse(ThunderPlayback.IsCloseStrike(adjacent, listener, 165f, false, 128));
        Assert.IsFalse(ThunderPlayback.IsCloseStrike(farther, listener, 165f, true, 128));
        Assert.IsTrue(ThunderPlayback.IsCloseStrike(new Vector3(0f, 0f, 126f),
            new Vector3(0f, 0f, 259f), 165f, true, 128));
    }

    [Test]
    public void ThunderFadesToSilenceWithDistance()
    {
        Assert.AreEqual(1f, ThunderPlayback.DistanceGain(0f, 1000f));
        Assert.AreEqual(0.25f, ThunderPlayback.DistanceGain(500f, 1000f));
        Assert.AreEqual(0f, ThunderPlayback.DistanceGain(1000f, 1000f));
        Assert.AreEqual(0f, ThunderPlayback.DistanceGain(1400f, 1000f));
    }

    [Test]
    public void RipplesFadeGraduallyAsTheirSourceSinksBelowTheSurface()
    {
        Assert.AreEqual(1f, RippleTrigger.DepthGain(0f, 8f));
        Assert.Greater(RippleTrigger.DepthGain(3f, 8f), 0f);
        Assert.Greater(RippleTrigger.DepthGain(3f, 8f), RippleTrigger.DepthGain(6f, 8f));
        Assert.AreEqual(0f, RippleTrigger.DepthGain(8f, 8f));
    }

    private sealed class FakeEnvironment : IAmbientEnvironment
    {
        public float Wind;
        public float Exposure = 1f;
        public bool HasFire;
        public Vector3 FireCenter;
        public float FireDistance;
        public bool HasTornado;
        public Vector3 TornadoCenter;
        public float TornadoDistance;
        public float TornadoStrength = 1f;
        public bool HasWildWind;
        public Vector3 WildWindCenter;
        public float WildWindDistance;
        public bool HasWater;
        public float WaterDistance;
        public float Flow;
        public float BurningCells;
        public float Rain;
        public float Greenery;
        public float NightLife;

        public bool TryReadWind(Vector3 listener, out float speed, out float exposure)
        {
            speed = Wind;
            exposure = Exposure;
            return true;
        }

        public float WaterDepth(Vector3 listener) => 0f;

        public bool TryReadFire(Vector3 listener, float radius, out Vector3 center, out float distance)
        {
            center = FireCenter;
            distance = FireDistance;
            return HasFire;
        }

        public bool TryReadTornado(Vector3 listener, float radius, out Vector3 center, out float distance, out float strength)
        {
            center = TornadoCenter;
            distance = TornadoDistance;
            strength = TornadoStrength;
            return HasTornado;
        }

        public bool TryReadWildWind(Vector3 listener, float radius, out Vector3 center, out float distance)
        {
            center = WildWindCenter;
            distance = WildWindDistance;
            return HasWildWind;
        }

        public bool TryReadWater(Vector3 listener, float radius, out Vector3 center, out float distance, out float flow)
        {
            center = new Vector3(WaterDistance, 0f, 0f);
            distance = WaterDistance;
            flow = Flow;
            return HasWater;
        }

        public bool TryReadBlaze(Vector3 listener, float radius, out Vector3 center, out float cells)
        {
            center = FireCenter;
            cells = BurningCells;
            return BurningCells > 0f;
        }

        public float ReadRain(Vector3 listener) => Rain;

        public float ReadGreenery(Vector3 listener) => Greenery;

        public float ReadNightLife(Vector3 listener) => NightLife;

        public bool TryFindRadio(Vector3 listener, float radius, out Vector3 position)
        {
            position = default;
            return false;
        }

        public bool TryPickCliff(Vector3 listener, float radius, out Vector3 point)
        {
            point = default;
            return false;
        }
    }

    [Test]
    public void FootstepBurstLeavesCapacityForProtectedRequests()
    {
        var queue = new SoundRequestQueue(8, 4);
        for (int i = 0; i < 40; i++) queue.SubmitOrdinary(Step(i));

        Assert.AreEqual(8, queue.OrdinaryCount);
        Assert.AreEqual(32, queue.DroppedOrdinary);
        Assert.AreEqual(SubmitResult.Accepted, queue.SubmitCritical(Step(0).AsProtected()));
        Assert.AreEqual(SubmitResult.Accepted, queue.SubmitCritical(Step(1).AsProtected()));
        Assert.AreEqual(2, queue.CriticalCount);
        Assert.AreEqual(0, queue.DroppedCritical);
    }

    [Test]
    public void OrdinaryOverflowKeepsTheOldestAndReportsFull()
    {
        var queue = new SoundRequestQueue(3, 2);
        for (int i = 0; i < 5; i++) queue.SubmitOrdinary(Step(i));

        Assert.AreEqual(SubmitResult.Full, queue.SubmitOrdinary(Step(9)));
        Assert.IsTrue(queue.TryDequeueOrdinary(out SoundRequest first));
        Assert.AreEqual(0f, first.Position.x);
        Assert.IsTrue(queue.TryDequeueOrdinary(out SoundRequest second));
        Assert.AreEqual(1f, second.Position.x);
    }

    [Test]
    public void CriticalOverflowKeepsTheNewest()
    {
        var queue = new SoundRequestQueue(2, 2);
        for (int i = 0; i < 5; i++) queue.SubmitCritical(Step(i).AsProtected());

        Assert.AreEqual(2, queue.CriticalCount);
        Assert.AreEqual(3, queue.DroppedCritical);
        Assert.IsTrue(queue.TryDequeueCritical(out SoundRequest a));
        Assert.IsTrue(queue.TryDequeueCritical(out SoundRequest b));
        Assert.AreEqual(3f, a.Position.x);
        Assert.AreEqual(4f, b.Position.x);
        Assert.IsFalse(queue.TryDequeueCritical(out _));
    }

    [Test]
    public void ClearDropsPendingRequestsOfBothRings()
    {
        var queue = new SoundRequestQueue(4, 4);
        queue.SubmitOrdinary(Step(1));
        queue.SubmitCritical(Step(2).AsProtected());
        queue.Clear();

        Assert.AreEqual(0, queue.OrdinaryCount);
        Assert.AreEqual(0, queue.CriticalCount);
        Assert.IsFalse(queue.TryDequeueOrdinary(out _));
    }

    [Test]
    [Category("Performance")]
    public void SubmitAndDequeueDoNotAllocateOnceWarm()
    {
        var queue = new SoundRequestQueue(8, 4);
        var request = Step(3).WithSurface(SoundSurface.Sand, 1).WithCell(Position2Int.Pack(3, 4)).WithBody(0.4f, 0.6f);
        AllocationAssert.Zero(() =>
        {
            queue.SubmitOrdinary(request);
            queue.SubmitCritical(request);
            queue.TryDequeueCritical(out _);
            queue.TryDequeueOrdinary(out _);
        }, 64, "SoundRequestQueue");
    }

    [Test]
    public void NeighbouringCellsWithTheSameZAreIndependent()
    {
        var dedupe = new SoundDedupe(64);
        long a = Position2Int.Pack(5, 7);
        long b = Position2Int.Pack(6, 7);
        dedupe.Mark(1, a, 0, 10.0, 0.0);

        Assert.IsTrue(dedupe.IsCoolingDown(1, a, 0, 1.0));
        Assert.IsFalse(dedupe.IsCoolingDown(1, b, 0, 1.0));
    }

    [Test]
    public void NegativeCellsKeepTheirOwnIdentity()
    {
        var dedupe = new SoundDedupe(64);
        long[] cells = { Position2Int.Pack(-1, -1), Position2Int.Pack(-1, 0), Position2Int.Pack(0, -1), Position2Int.Pack(0, 0) };
        for (int i = 0; i < cells.Length; i++)
            for (int j = i + 1; j < cells.Length; j++) Assert.AreNotEqual(cells[i], cells[j]);

        dedupe.Mark(1, cells[0], 0, 10.0, 0.0);
        Assert.IsTrue(dedupe.IsCoolingDown(1, cells[0], 0, 1.0));
        for (int i = 1; i < cells.Length; i++) Assert.IsFalse(dedupe.IsCoolingDown(1, cells[i], 0, 1.0), $"cell {i}");
    }

    [Test]
    public void FamilyAndLevelSeparateTheIdentity()
    {
        var dedupe = new SoundDedupe(64);
        long cell = Position2Int.Pack(2, 2);
        dedupe.Mark(1, cell, 0, 10.0, 0.0);

        Assert.IsFalse(dedupe.IsCoolingDown(2, cell, 0, 1.0));
        Assert.IsFalse(dedupe.IsCoolingDown(1, cell, 1, 1.0));
    }

    [Test]
    public void CollidingIdentitiesNeverAliasEachOther()
    {
        var dedupe = new SoundDedupe(16);
        for (int x = -20; x < 20; x++) dedupe.Mark(1, Position2Int.Pack(x, x * 3), 0, 100.0, 0.0);

        for (int x = -20; x < 20; x++)
        {
            long probe = Position2Int.Pack(x, x * 3 + 1);
            Assert.IsFalse(dedupe.IsCoolingDown(1, probe, 0, 1.0), $"x={x}");
        }
    }

    [Test]
    public void CooldownExpiresAndADroppedRequestLeavesNoCooldown()
    {
        var dedupe = new SoundDedupe(64);
        long played = Position2Int.Pack(1, 1);
        long dropped = Position2Int.Pack(9, 9);

        dedupe.Mark(1, played, 0, 2.0, 1.0);
        Assert.IsTrue(dedupe.IsCoolingDown(1, played, 0, 1.5));
        Assert.IsFalse(dedupe.IsCoolingDown(1, played, 0, 2.0));
        Assert.IsFalse(dedupe.IsCoolingDown(1, dropped, 0, 1.5));
    }

    [Test]
    [Category("Performance")]
    public void DedupeChecksAndMarksDoNotAllocate()
    {
        var dedupe = new SoundDedupe(64);
        long cell = Position2Int.Pack(-4, 8);
        double now = 0.0;
        AllocationAssert.Zero(() =>
        {
            now += 0.01;
            if (!dedupe.IsCoolingDown(1, cell, 0, now)) dedupe.Mark(1, cell, 0, now + 0.1, now);
        }, 64, "SoundDedupe");
    }

    [Test]
    public void TopKStaysBoundedAndSortedAndReturnsLosers()
    {
        var topK = new SoundTopK(3);
        float[] scores = { 0.2f, 0.9f, 0.5f, 0.1f, 0.7f, 0.95f };
        int losers = 0;
        for (int i = 0; i < scores.Length; i++)
            if (topK.Offer(Candidate(scores[i], i), out SoundCandidate loser))
            {
                losers++;
                Assert.Less(loser.Score, 0.9f);
            }

        Assert.AreEqual(3, topK.Count);
        Assert.AreEqual(3, losers);
        Assert.AreEqual(0.95f, topK.At(0).Score);
        Assert.AreEqual(0.9f, topK.At(1).Score);
        Assert.AreEqual(0.7f, topK.At(2).Score);
    }

    [Test]
    public void TopKFindsIdentityAndRemovesIt()
    {
        var topK = new SoundTopK(4);
        topK.Offer(Candidate(0.5f, 11), out _);
        topK.Offer(Candidate(0.6f, 12), out _);
        topK.Offer(Candidate(0.4f, 13), out _);

        int at = topK.FindIdentity(1, 12, 0);
        Assert.AreEqual(0, at);
        Assert.AreEqual(-1, topK.FindIdentity(1, 14, 0));
        topK.RemoveAt(at);
        Assert.AreEqual(2, topK.Count);
        Assert.AreEqual(-1, topK.FindIdentity(1, 12, 0));
    }

    [Test]
    [Category("Performance")]
    public void TopKOfferDoesNotAllocate()
    {
        var topK = new SoundTopK(4);
        float s = 0f;
        AllocationAssert.Zero(() =>
        {
            s += 0.013f;
            topK.Offer(Candidate(s % 1f, (long)(s * 100f)), out _);
            if (topK.Count == topK.Capacity) topK.Clear();
        }, 64, "SoundTopK");
    }

    [Test]
    public void MissingSurfaceFallsBackToTheUnknownEntry()
    {
        var grass = new SoundCueEntry { Cue = SoundCue.Footstep, Surface = SoundSurface.Grass, Clips = new[] { Clip() } };
        var fallback = new SoundCueEntry { Cue = SoundCue.Footstep, Surface = SoundSurface.Unknown, Clips = new[] { Clip() } };
        var table = new SoundCueTable(new[] { grass, fallback }, null);

        Assert.AreEqual(0, table.Find(SoundCue.Footstep, SoundSurface.Grass));
        Assert.AreEqual(1, table.Find(SoundCue.Footstep, SoundSurface.Sand));
        Assert.AreEqual(1, table.Find(SoundCue.Footstep, SoundSurface.Unknown));
        Assert.AreEqual(-1, table.Find(SoundCue.Land, SoundSurface.Grass));
        Assert.AreEqual(-1, table.Find(SoundCue.None, SoundSurface.Grass));
    }

    [Test]
    public void EntriesWithoutClipsAreSkippedSoTheFallbackStillWorks()
    {
        var empty = new SoundCueEntry { Cue = SoundCue.Land, Surface = SoundSurface.Rock, Clips = new AudioClip[1] };
        var fallback = new SoundCueEntry { Cue = SoundCue.Land, Surface = SoundSurface.Unknown, Clips = new[] { Clip() } };
        var table = new SoundCueTable(new[] { empty, fallback }, null);

        Assert.AreEqual(1, table.Find(SoundCue.Land, SoundSurface.Rock));
    }

    [Test]
    public void ProfileOverrideReplacesTheDefaultForItsCue()
    {
        var custom = new SoundCueProfile { Cue = SoundCue.Gather, Radius = 7f };
        var table = new SoundCueTable(null, new[] { custom });

        Assert.AreEqual(7f, table.ProfileOf(SoundCue.Gather).Radius);
        Assert.AreEqual(SoundCueProfile.Default(SoundCue.Land).Radius, table.ProfileOf(SoundCue.Land).Radius);
    }

    [Test]
    public void NeutralModulationLeavesPitchAndVolumeUnchanged()
    {
        var entry = new SoundCueEntry();
        var profile = new SoundCueProfile { IntensityFloor = 0f };

        Assert.AreEqual(1.1f, SoundModulation.Pitch(1.1f, entry, SoundRequest.NeutralBody, SoundRequest.NeutralBody), 1e-5f);
        Assert.AreEqual(0.8f, SoundModulation.Volume(0.8f, entry, profile, 1f, SoundRequest.NeutralBody, SoundRequest.NeutralBody), 1e-5f);
    }

    [Test]
    public void BodyParametersMoveThePitchOnlyWhenTheEntryAsksForIt()
    {
        var flat = new SoundCueEntry();
        var shaped = new SoundCueEntry { SizePitch = -0.5f };

        Assert.AreEqual(1f, SoundModulation.Pitch(1f, flat, 1f, 0.5f), 1e-5f);
        Assert.Less(SoundModulation.Pitch(1f, shaped, 1f, 0.5f), 1f);
        Assert.GreaterOrEqual(SoundModulation.Pitch(1f, shaped, 1f, 0.5f), SoundModulation.PitchFloor);
    }

    [Test]
    public void OpposedCrowdsFillDifferentBucketsWithDifferentCentroids()
    {
        var field = new FootstepClusterField(8, 2, 30f, 0.1f, 0.3f, 0.8f, 0.05f, 1f, 16);
        Vector3 listener = Vector3.zero;
        Vector3 east = new Vector3(10f, 0f, 0f);
        Vector3 west = new Vector3(-10f, 0f, 0f);

        Assert.AreNotEqual(field.BucketOf(listener, east), field.BucketOf(listener, west));
        for (int i = 0; i < 6; i++)
        {
            field.Add(listener, east, 1f);
            field.Add(listener, west, 1f);
        }
        field.Advance(0.2f);

        int e = field.BucketOf(listener, east);
        int w = field.BucketOf(listener, west);
        Assert.Greater(field.TargetOf(e), 0f);
        Assert.Greater(field.TargetOf(w), 0f);
        Assert.Greater(field.CentroidOf(e).x, 0f);
        Assert.Less(field.CentroidOf(w).x, 0f);
    }

    [Test]
    public void ClusterLevelRespectsTheCeilingAndDecaysToSilence()
    {
        var field = new FootstepClusterField(4, 1, 30f, 0.1f, 5f, 0.6f, 0.01f, 0.2f, 100);
        Vector3 pos = new Vector3(5f, 0f, 0f);
        int bucket = field.BucketOf(Vector3.zero, pos);

        for (int i = 0; i < 50; i++) field.Add(Vector3.zero, pos, 1f);
        field.Advance(0.1f);
        Assert.LessOrEqual(field.LevelOf(bucket), 0.6f + 1e-4f);
        Assert.Greater(field.LevelOf(bucket), 0.3f);

        for (int i = 0; i < 100; i++) field.Advance(0.1f);
        Assert.AreEqual(0f, field.LevelOf(bucket));
    }

    [Test]
    public void ClusterBucketRefusesHitsBeyondItsBound()
    {
        var field = new FootstepClusterField(4, 1, 30f, 1f, 0.3f, 0.8f, 0.05f, 1f, 3);
        Vector3 pos = new Vector3(5f, 0f, 0f);
        int accepted = 0;
        for (int i = 0; i < 10; i++) if (field.Add(Vector3.zero, pos, 1f)) accepted++;

        Assert.AreEqual(3, accepted);
    }

    [Test]
    [Category("Performance")]
    public void ClusterAddAndAdvanceDoNotAllocate()
    {
        var field = new FootstepClusterField(8, 2, 30f, 0.1f, 0.3f, 0.8f, 0.05f, 1f, 16);
        Vector3 pos = new Vector3(6f, 0f, -3f);
        AllocationAssert.Zero(() =>
        {
            field.Add(Vector3.zero, pos, 1f);
            field.Advance(0.05f);
        }, 64, "FootstepClusterField");
    }

    [Test]
    public void AmbienceGateKeepsItsStateBetweenTheTwoThresholds()
    {
        var gate = new AmbienceGate();

        gate.Evaluate(0.1f, 0.2f, 0.1f);
        Assert.IsFalse(gate.On);
        gate.Evaluate(0.25f, 0.2f, 0.1f);
        Assert.IsTrue(gate.On);
        gate.Evaluate(0.15f, 0.2f, 0.1f);
        Assert.IsTrue(gate.On);
        gate.Evaluate(0.05f, 0.2f, 0.1f);
        Assert.IsFalse(gate.On);
        Assert.AreEqual(0f, gate.Target);
    }

    [Test]
    public void AmbienceGateSmoothsUpAndFinishesAtZero()
    {
        var gate = new AmbienceGate();
        gate.Evaluate(0.8f, 0.2f, 0.1f);
        gate.Advance(0.1f, 1f, 1f);
        Assert.Greater(gate.Level, 0f);
        Assert.Less(gate.Level, 0.8f);

        gate.Evaluate(0f, 0.2f, 0.1f);
        for (int i = 0; i < 200; i++) gate.Advance(0.1f, 1f, 1f);
        Assert.AreEqual(0f, gate.Level);
        Assert.IsFalse(gate.Active);
    }

    [Test]
    public void AmbienceWithoutClipsStaysSilentEvenInAStrongWind()
    {
        var library = ScriptableObject.CreateInstance<AmbientLibrary>();
        try
        {
            var ambience = new ParametricAmbience();
            var env = new FakeEnvironment { Wind = 50f, HasFire = true, FireDistance = 1f };
            ambience.Evaluate(library, env, true, Vector3.zero);

            Assert.IsFalse(ambience.WindOn);
            Assert.IsFalse(ambience.FireOn);
        }
        finally
        {
            Object.DestroyImmediate(library);
        }
    }

    [Test]
    public void AmbienceFollowsTheEnvironmentAndNeedsAListener()
    {
        var library = ScriptableObject.CreateInstance<AmbientLibrary>();
        var clip = Clip();
        try
        {
            library.Wind.Clip = clip;
            library.Fire.Clip = clip;
            var ambience = new ParametricAmbience();
            var env = new FakeEnvironment { Wind = 20f, HasFire = true, FireCenter = new Vector3(5f, 0f, 0f), FireDistance = 5f };

            ambience.Evaluate(library, env, false, Vector3.zero);
            Assert.IsFalse(ambience.WindOn);
            Assert.IsFalse(ambience.FireOn);

            ambience.Evaluate(library, env, true, Vector3.zero);
            Assert.IsTrue(ambience.WindOn);
            Assert.IsTrue(ambience.FireOn);

            env.Wind = 0f;
            env.HasFire = false;
            ambience.Evaluate(library, env, true, Vector3.zero);
            Assert.IsFalse(ambience.WindOn);
            Assert.IsFalse(ambience.FireOn);
        }
        finally
        {
            Object.DestroyImmediate(clip);
            Object.DestroyImmediate(library);
        }
    }

    [Test]
    public void LowlandWindOnlyAudibleDuringGusts()
    {
        var library = ScriptableObject.CreateInstance<AmbientLibrary>();
        var clip = Clip();
        try
        {
            library.Wind.Clip = clip;
            var ambience = new ParametricAmbience();
            var env = new FakeEnvironment { Wind = 2f, Exposure = 0f };
            ambience.Evaluate(library, env, true, Vector3.zero);
            Assert.IsFalse(ambience.WindOn);

            env.Wind = 7f;
            ambience.Evaluate(library, env, true, Vector3.zero);
            Assert.IsTrue(ambience.WindOn);

            for (int i = 0; i < 60; i++) ambience.Evaluate(library, env, true, Vector3.zero);
            Assert.IsFalse(ambience.WindOn);

            env.Exposure = 1f;
            ambience.Evaluate(library, env, true, Vector3.zero);
            Assert.IsTrue(ambience.WindOn);
        }
        finally
        {
            Object.DestroyImmediate(clip);
            Object.DestroyImmediate(library);
        }
    }

    [Test]
    public void ShoreGainSuppressesDryShorePopsAndRampsIntoShallowWater()
    {
        Assert.AreEqual(0f, RippleTrigger.ShoreGain(0.5f, 0.15f, 0.65f));
        Assert.AreEqual(0f, RippleTrigger.ShoreGain(0.15f, 0.15f, 0.65f));
        float atWaterline = RippleTrigger.ShoreGain(0f, 0.15f, 0.65f);
        float ankleDeep = RippleTrigger.ShoreGain(-0.15f, 0.15f, 0.65f);
        Assert.Greater(atWaterline, 0f);
        Assert.Less(atWaterline, ankleDeep);
        Assert.AreEqual(0f, RippleTrigger.ShoreGain(-0.65f, 0.15f, 0.65f));
    }

    [Test]
    public void TornadoAndWildWindUseWindFallbackAndRespectListener()
    {
        var library = ScriptableObject.CreateInstance<AmbientLibrary>();
        var windClip = Clip();
        try
        {
            library.Wind.Clip = windClip;
            var ambience = new ParametricAmbience();
            var env = new FakeEnvironment
            {
                HasTornado = true,
                TornadoCenter = new Vector3(40f, 0f, 0f),
                TornadoDistance = 40f,
                TornadoStrength = 0.8f,
                HasWildWind = true,
                WildWindCenter = new Vector3(0f, 0f, 30f),
                WildWindDistance = 30f
            };

            ambience.Evaluate(library, env, false, Vector3.zero);
            Assert.IsFalse(ambience.TornadoOn);
            Assert.IsFalse(ambience.WildWindOn);

            ambience.Evaluate(library, env, true, Vector3.zero);
            Assert.IsTrue(ambience.TornadoOn);
            Assert.IsTrue(ambience.WildWindOn);

            env.HasTornado = false;
            env.HasWildWind = false;
            ambience.Evaluate(library, env, true, Vector3.zero);
            Assert.IsFalse(ambience.TornadoOn);
            Assert.IsFalse(ambience.WildWindOn);
        }
        finally
        {
            Object.DestroyImmediate(windClip);
            Object.DestroyImmediate(library);
        }
    }

    [Test]
    public void NewActionAndDamageCuesAreValidAndGroupedForDedupe()
    {
        Assert.IsTrue(SoundCues.IsValid(SoundCue.Attack));
        Assert.IsTrue(SoundCues.IsValid(SoundCue.Damage));
        Assert.IsTrue(SoundCues.IsValid(SoundCue.Burn));
        Assert.IsTrue(SoundCues.IsValid(SoundCue.WindHit));
        Assert.IsTrue(SoundCues.IsValid(SoundCue.LightningHit));
        Assert.AreEqual(SoundCue.Damage, SoundCueProfile.Default(SoundCue.Burn).FamilyOrSelf);
        Assert.AreEqual(SoundCue.Damage, SoundCueProfile.Default(SoundCue.WindHit).FamilyOrSelf);
        Assert.AreEqual(SoundCue.Damage, SoundCueProfile.Default(SoundCue.LightningHit).FamilyOrSelf);
    }

    [Test]
    public void SurroundingsSoundOnlyWhenTheWorldHasThem()
    {
        var library = ScriptableObject.CreateInstance<AmbientLibrary>();
        var clip = Clip();
        try
        {
            library.Stream.Clip = clip;
            library.Rain.Clip = clip;
            library.Blaze.Clip = clip;
            library.Foliage.Clip = clip;
            library.Crickets.Clip = clip;
            var ambience = new ParametricAmbience();
            var env = new FakeEnvironment
            {
                HasWater = true, WaterDistance = 5f, Flow = 1f, Wind = 20f, Greenery = 1f, NightLife = 1f,
                BurningCells = library.BlazeCells.y
            };

            ambience.Evaluate(library, env, false, Vector3.zero);
            Assert.IsFalse(ambience.StreamOn || ambience.RainOn || ambience.BlazeOn || ambience.FoliageOn || ambience.CricketsOn);

            ambience.Evaluate(library, env, true, Vector3.zero);
            Assert.IsTrue(ambience.StreamOn && ambience.BlazeOn && ambience.FoliageOn && ambience.CricketsOn);
            Assert.IsFalse(ambience.RainOn);

            env.Rain = 1f;
            env.WaterDistance = library.Stream.Radius;
            env.BurningCells = 1f;
            env.Greenery = 0f;
            ambience.Evaluate(library, env, true, Vector3.zero);
            Assert.IsTrue(ambience.RainOn);
            Assert.IsFalse(ambience.CricketsOn, "Insects fall silent in the rain");
            Assert.IsFalse(ambience.StreamOn || ambience.FoliageOn);
            Assert.IsFalse(ambience.BlazeOn, "One burning cell is a campfire");
        }
        finally
        {
            Object.DestroyImmediate(clip);
            Object.DestroyImmediate(library);
        }
    }

    [Test]
    public void BlazeWeighsBurningCellsByDistance()
    {
        var cells = new NativeArray<long>(3, Allocator.Temp);
        cells[0] = Position2Int.Pack(0, 0);
        cells[1] = Position2Int.Pack(4, 0);
        cells[2] = Position2Int.Pack(500, 0);
        float2 at = FireEvent.CellCenter(cells[0]);

        float near = FireEvent.Blaze(cells, at, 40f, out float2 center);
        Assert.Greater(near, 1f);
        Assert.Less(near, 2f);
        Assert.Greater(center.x, at.x);
        Assert.AreEqual(0f, FireEvent.Blaze(cells, at + new float2(0f, 300f), 40f, out _));
        cells.Dispose();
    }

    [Test]
    public void SnowUnderFootFollowsHeightSlopeAndSeason()
    {
        var settings = new ChunkGenerationSettings { snowValley = new Vector2(170f, 260f), snowWall = new Vector2(2800f, 4500f), snowSeasonShift = 40f };
        Assert.AreEqual(0f, WorldContactAudio.SnowCover(settings, 100f, 0f, 1f, 0f));
        Assert.Greater(WorldContactAudio.SnowCover(settings, 300f, 0f, 1f, 0f), 0.9f);
        Assert.AreEqual(0f, WorldContactAudio.SnowCover(settings, 300f, 0f, 0.2f, 0f));
        Assert.AreEqual(0f, WorldContactAudio.SnowCover(settings, 300f, 0.5f, 1f, 0f));
        Assert.Greater(WorldContactAudio.SnowCover(settings, 215f, 0f, 1f, -1f), WorldContactAudio.SnowCover(settings, 215f, 0f, 1f, 1f));
    }

    [Test]
    public void SubmersionStaysClearUntilEarsPassStartDepth()
    {
        Assert.AreEqual(0f, AmbientSystem.ComputeSubmersion(0f, 0.05f, 0.45f));
        Assert.AreEqual(0f, AmbientSystem.ComputeSubmersion(0.05f, 0.05f, 0.45f));
        float mid = AmbientSystem.ComputeSubmersion(0.25f, 0.05f, 0.45f);
        Assert.Greater(mid, 0f);
        Assert.Less(mid, 1f);
        Assert.AreEqual(0.5f, mid, 0.001f);
        Assert.AreEqual(1f, AmbientSystem.ComputeSubmersion(0.45f, 0.05f, 0.45f));
        Assert.AreEqual(1f, AmbientSystem.ComputeSubmersion(2f, 0.05f, 0.45f));
    }

    [Test]
    public void ARestingBodyBreathesAtItsOwnPace()
    {
        float elapsed = 0f;
        int breaths = 0;
        for (int i = 0; i < 101; i++)
            if (WorldContactAudio.BreathDue(ref elapsed, 0.1f)) breaths++;
        Assert.GreaterOrEqual(breaths, 2);
        Assert.LessOrEqual(breaths, 4);
    }

    [Test]
    public void ActCuesAreValidAndABodyImpactJoinsTheDamageFamily()
    {
        Assert.IsTrue(SoundCues.IsValid(SoundCue.Eat));
        Assert.IsTrue(SoundCues.IsValid(SoundCue.Breath));
        Assert.IsTrue(SoundCues.IsValid(SoundCue.Break));
        Assert.IsTrue(SoundCues.IsValid(SoundCue.Build));
        Assert.Less((int)SoundSurface.Snow, SoundCues.SurfaceCount);
        Assert.AreEqual(SoundCue.Damage, SoundCueProfile.Default(SoundCue.BodyImpact).FamilyOrSelf);
    }

    [Test]
    public void SteadyLoopsOfAFullAmbienceDoNotPushEachOtherOut()
    {
        float[] steady = { AmbienceScore.Fire, AmbienceScore.Rain, AmbienceScore.Wind, AmbienceScore.Stream };
        var tickets = new VoiceTicket[1];
        foreach (float held in steady)
        {
            var budget = new VoiceBudget(28, VoiceBudgetSettings.DefaultRules());
            while (budget.TryAcquire(VoiceCategory.Ambience, VoiceProtection.None, held, 0, 1, tickets)) { }
            Assert.Greater(budget.Count(VoiceCategory.Ambience), 9, "Every loop of the world has a place");
            foreach (float incoming in steady)
                Assert.AreEqual(VoiceVerdict.Reject, budget.Evaluate(VoiceCategory.Ambience, VoiceProtection.None, incoming, out _));
            Assert.AreEqual(VoiceVerdict.Reject, budget.Evaluate(VoiceCategory.Ambience, VoiceProtection.None, AmbienceScore.Extra, out _));
            Assert.AreEqual(VoiceVerdict.Displace, budget.Evaluate(VoiceCategory.Ambience, VoiceProtection.Protected, AmbienceScore.Tornado, out _));
        }
    }

    [Test]
    public void LoudWorldCuesKeepTheirLoudnessNearAndEndAtTheirRadius()
    {
        foreach (SoundCue cue in new[] { SoundCue.LightningHit, SoundCue.WindHit })
        {
            SoundCueProfile profile = SoundCueProfile.Default(cue);
            Assert.Greater(profile.NearDistance, 1f);
            Assert.Less(profile.NearDistance, profile.Radius);
        }
        Assert.AreEqual(0f, SoundCueProfile.Default(SoundCue.Footstep).NearDistance);
    }
}
