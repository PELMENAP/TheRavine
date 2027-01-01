using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

[Category("Performance")]
public class LifePerfTests
{
    private SimulationRules _rules;
    private ColonyDebugSettings _debug;

    [SetUp]
    public void SetUp()
    {
        SimulationClock.Reset();
        _rules = TestRules.Bind();
    }

    [TearDown]
    public void TearDown()
    {
        ColonyDebugSettings.Release();
        if (_debug != null) UnityEngine.Object.DestroyImmediate(_debug);
        _debug = null;
        TestRules.Release(_rules);
        SimulationClock.Reset();
    }

    [Test]
    public void PercentileOfOneToHundredIsTheNinetyFifthRank()
    {
        var buffer = new double[100];
        for (int i = 0; i < 100; i++) buffer[i] = 100 - i;
        Assert.AreEqual(95d, PerfRecorders.Percentile(buffer, 100, 0.95));
    }

    [Test]
    public void PercentileMatchesTheSortedRankOnShuffledData()
    {
        var rng = new System.Random(5);
        for (int n = 1; n <= 300; n += 7)
        {
            var data = new double[n];
            for (int i = 0; i < n; i++) data[i] = rng.Next(0, 40);
            var sorted = (double[])data.Clone();
            Array.Sort(sorted);
            int rank = Math.Max((int)Math.Ceiling(0.95 * n) - 1, 0);
            Assert.AreEqual(sorted[rank], PerfRecorders.Percentile(data, n, 0.95), $"n = {n}");
        }
    }

    [Test]
    public void PercentileOfOneSampleIsThatSample()
    {
        var buffer = new[] { 7d, 99d };
        Assert.AreEqual(7d, PerfRecorders.Percentile(buffer, 1, 0.95));
        Assert.AreEqual(0d, PerfRecorders.Percentile(buffer, 0, 0.95));
    }

    [Test]
    public void SummarizeReadsMeanMaxSumAndTheTail()
    {
        var buffer = new double[20];
        for (int i = 0; i < 19; i++) buffer[i] = 1d;
        buffer[19] = 61d;
        PerfRecorders.Summarize(buffer, 20, out double mean, out double p95, out double max, out double sum);
        Assert.AreEqual(80d, sum);
        Assert.AreEqual(4d, mean);
        Assert.AreEqual(61d, max);
        Assert.AreEqual(1d, p95, "rank 19 of 20 is still a body sample");

        PerfRecorders.Summarize(buffer, 0, out mean, out p95, out max, out sum);
        Assert.AreEqual(0d, mean + p95 + max + sum);
    }

    [Test]
    public void StatsAllocateNothing()
    {
        var buffer = new double[PerfRecorders.Capacity];
        AllocationAssert.Zero(() =>
        {
            for (int i = 0; i < buffer.Length; i++) buffer[i] = (i * 7919) % 1000;
            PerfRecorders.Summarize(buffer, buffer.Length, out _, out _, out _, out _);
        }, 16, "PerfRecorders.Summarize");

        using var perf = new PerfRecorders();
        AllocationAssert.Zero(() =>
        {
            for (int i = 0; i < PerfRecorders.SourceCount; i++) perf.TryTakeStats(i, out _, out _, out _);
            perf.Take();
        }, 16, "PerfRecorders.TryTakeStats");
    }

    [Test]
    public void ColumnsCarryThePhasesAndTheFrame()
    {
        string[] columns = PerfRecorders.Columns;
        CollectionAssert.AllItemsAreUnique(columns);
        foreach (string marker in PerfRecorders.Markers)
            Assert.Contains("perf_" + PerfRecorders.Snake(marker) + "_ms", columns, marker);

        foreach (string name in new[]
        {
            "BiosphereSystem.Sync", "BiosphereSystem.Reseed", "BiosphereSystem.Schedule", "BiosphereSystem.Wait",
            "BiosphereSystem.Collect", "BiosphereSystem.View", "CritterSystem.Sync", "CritterSystem.Reseed",
            "CritterSystem.Schedule", "CritterSystem.Wait", "CritterSystem.Finish", "CritterSystem.View",
            "CritterSystem.Resolve", "ColonyFood.Tick", "ChunkFoodIndex.TickEcology",
        })
        {
            string stem = "perf_" + PerfRecorders.Snake(name) + "_ms";
            Assert.Contains(stem, columns);
            Assert.Contains(stem + "_p95", columns);
        }

        Assert.Contains("perf_biosphere_system_wait_ms_p95", columns);
        Assert.Contains("perf_frame_ms_p95", columns);
        Assert.Contains("perf_frame_ms_max", columns);
        Assert.Contains("perf_gc_alloc_bytes", columns);
        Assert.AreEqual("perf_gc_alloc_bytes", columns[columns.Length - 1]);
    }

    private void SetPerf(bool on)
    {
        if (_debug == null) _debug = ScriptableObject.CreateInstance<ColonyDebugSettings>();
        typeof(ColonyDebugSettings).GetField("perfColumnsEnabled", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_debug, on);
        ColonyDebugSettings.Bind(_debug);
        SimulationRules.Bind(_rules);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void HeaderAndWorldRowHaveTheSameColumnCount(bool perf)
    {
        SetPerf(perf);
        var registry = new ColonyRegistry();
        var writer = new StringWriter();
        SimulationLog log = null;
        try
        {
            registry.Add(new float2(0f, 0f), null, 8);
            log = new SimulationLog(writer);
            log.Sample(10.0, registry, 0, null, null, null);
            log.Dispose();

            var lines = writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.GreaterOrEqual(lines.Length, 2);
            string[] header = lines[0].TrimEnd('\r').Split(',');
            Assert.AreEqual(perf, Array.IndexOf(header, "perf_frame_ms_p95") >= 0);
            for (int i = 1; i < lines.Length; i++)
                Assert.AreEqual(header.Length, lines[i].TrimEnd('\r').Split(',').Length, $"row {i}");
        }
        finally
        {
            log?.Dispose();
            registry.Dispose();
        }
    }

    [Test]
    public void ConsecutiveSamplesKeepTheWorldPrefixAndFlushEveryRow()
    {
        SetPerf(false);
        using var registry = new ColonyRegistry();
        registry.Add(new float2(0f, 0f), null, 8);
        var writer = new StringWriter { NewLine = "\n" };
        using (var log = new SimulationLog(writer))
        {
            log.Sample(1.23456789, registry, 0, null, null, null);
            StringAssert.Contains("\n1.23457,", writer.ToString());
            log.Sample(2.0, registry, 0, null, null, null);
        }
        var rows = writer.ToString().Split('\n');
        Assert.AreEqual(4, rows.Length);
        StringAssert.StartsWith("time_s,season,winter,scope,colony_id,alive,born,died,", rows[0]);
        StringAssert.StartsWith("2,", rows[2]);
        for (int i = 1; i <= 2; i++)
        {
            StringAssert.Contains(",world,-1,0,0,0,", rows[i]);
            Assert.AreEqual(rows[0].Split(',').Length, rows[i].Split(',').Length);
        }
        Assert.IsEmpty(rows[3]);
    }
}
