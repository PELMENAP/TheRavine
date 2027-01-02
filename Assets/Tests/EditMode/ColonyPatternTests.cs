using System;
using System.Runtime.InteropServices;
using NUnit.Framework;
using TheRavine.EntitySystem.AI.Colony;
using Unity.Mathematics;
using UnityEngine;

[Category("Regression")]
public class ColonyPatternTests
{
    private static void Unmanaged<T>() where T : unmanaged { }

    [Test]
    public void FoundersCoverSixMotifsDeterministicallyWithoutSimulationOrRandomDraws()
    {
        Unmanaged<ColonyPattern>();
        Assert.AreEqual(9, Marshal.SizeOf<ColonyPattern>());
        var random = UnityEngine.Random.state;
        int seen = 0;
        for (int id = 1; id <= ColonyPattern.MaxCode; id++)
        {
            var a = new ColonyPattern(ColonyPattern.Founder(id));
            var b = new ColonyPattern(ColonyPattern.Founder(id));
            Assert.AreEqual(a, b);
            Assert.Greater(((Color)a.Ink).grayscale, ((Color)a.Field).grayscale + 0.2f);
            seen |= 1 << (int)a.Shape;
        }
        Assert.AreEqual(63, seen);
        Assert.AreEqual(0, ColonyPattern.Founder(-1));
        Assert.AreEqual(random, UnityEngine.Random.state);
        AllocationAssert.Zero(() => _ = new ColonyPattern(ColonyPattern.Daughter(3, 17)), 128, "emblem");
    }

    [Test]
    public void BudKeepsParentPaletteAndDriftsByAtMostOneMotif()
    {
        byte parent = ColonyPattern.Founder(1);
        for (int id = 2; id < 500; id++)
        {
            byte child = ColonyPattern.Daughter(parent, id);
            Assert.AreEqual(child, ColonyPattern.Daughter(parent, id));
            Assert.AreNotEqual(parent, child);
            var a = new ColonyPattern(parent);
            var b = new ColonyPattern(child);
            Color.RGBToHSV(a.Field, out float first, out _, out _);
            Color.RGBToHSV(b.Field, out float second, out _, out _);
            float drift = Mathf.Abs(Mathf.DeltaAngle(first * 360f, second * 360f));
            Assert.That(drift, Is.InRange(7f, 19f));
            int step = Math.Abs((int)a.Shape - (int)b.Shape);
            Assert.LessOrEqual(Math.Min(step, 6 - step), 1);
            parent = child;
        }
    }

    [Test]
    public void ChangingTheLineageOnlyChangesTheVisualCode()
    {
        var rules = TestRules.Bind();
        try
        {
            using var registry = new ColonyRegistry();
            var parent = registry.Add(float2.zero, null, 8);
            var child = registry.Add(new float2(100, 100), null, 8);
            var wild = registry.Add(float2.zero, null, 8, true);
            var genome = child.Genome;
            var tasks = child.Tasks;
            var nest = child.Nest;
            var before = UnityEngine.Random.state;
            child.FoundPattern(parent);
            Assert.AreEqual(ColonyPattern.Daughter(parent.PatternCode, child.ColonyId), child.PatternCode);
            Assert.AreEqual(before, UnityEngine.Random.state);
            Assert.AreEqual(genome, child.Genome);
            Assert.AreSame(tasks, child.Tasks);
            Assert.AreSame(nest, child.Nest);
            Assert.AreEqual(0, wild.PatternCode);
            child.FoundPattern(null);
            Assert.AreEqual(ColonyPattern.Founder(child.ColonyId), child.PatternCode);
        }
        finally { TestRules.Release(rules); }
    }

    [Test]
    public void AgentAndCaravanCarryTheSameEmblemAndRejectUnknownCodes()
    {
        byte code = ColonyPattern.Daughter(1, 2);
        var data = new byte[AgentSnapshotCodec.HeaderSize + AgentSnapshotCodec.EntrySize];
        AgentSnapshotCodec.WriteHeader(data, 1, 500, 1, default);
        AgentSnapshotCodec.WriteEntry(data, 0, 3, default, default, 0, 2, code);
        Assert.IsTrue(AgentSnapshotCodec.TryReadHeader(data, data.Length, out var h));
        Assert.IsTrue(AgentSnapshotCodec.TryReadEntry(data, 0, in h, out _, out _, out _, out _, out byte pattern));
        Assert.AreEqual(code, pattern);
        data[^1] = 255;
        Assert.IsFalse(AgentSnapshotCodec.TryReadEntry(data, 0, in h, out _, out _, out _, out _));

        var caravan = new CaravanSnapshotCodec.Entry { Id = 1, Kind = CargoKind.Food, Pattern = code };
        CaravanSnapshotCodec.WriteEntry(data, 0, in caravan);
        Assert.IsTrue(CaravanSnapshotCodec.TryReadEntry(data, 0, out var read));
        Assert.AreEqual(code, read.Pattern);
        caravan.Pattern = 255;
        CaravanSnapshotCodec.WriteEntry(data, 0, in caravan);
        Assert.IsFalse(CaravanSnapshotCodec.TryReadEntry(data, 0, out _));
    }

    [Test]
    public void BannerCoordinatesAreBounded()
    {
        var places = new BoardPlace[1];
        places[0].ColonyId = 12;
        places[0].Pattern = ColonyPattern.Founder(12);
        places[0].Banners.Add(new float2(12, 4));
        byte[] bytes = ColonyBoard.EncodePlaces(places);
        var copy = new BoardPlace[1];
        Assert.IsTrue(ColonyBoard.TryDecodePlaces(bytes, copy, out int n));
        Assert.AreEqual(1, n);
        Assert.IsTrue(places[0].Equals(copy[0]));
        Assert.IsFalse(ColonyBoard.TryDecodePlaces(bytes.AsSpan(0, bytes.Length - 1).ToArray(), copy, out _));
        BitConverter.TryWriteBytes(bytes.AsSpan(bytes.Length - 4), float.NaN);
        Assert.IsFalse(ColonyBoard.TryDecodePlaces(bytes, copy, out _));
        bytes[13] = 255;
        Assert.IsFalse(ColonyBoard.TryDecodePlaces(bytes, copy, out _));
    }
}
