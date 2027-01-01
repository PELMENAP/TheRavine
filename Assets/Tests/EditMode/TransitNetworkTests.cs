using System.Collections.Generic;
using NUnit.Framework;
using TheRavine.Base;
using Unity.Mathematics;
using UnityEngine;

[Category("Core")]
public class TransitNetworkTests
{
    private static TransitNetwork BuildRandom(int seed, int count, float halfExtent = 2000f, float poleSpacing = 100f)
    {
        var rng = new Unity.Mathematics.Random((uint)(seed | 1));
        var ids = new int[count];
        var nests = new float2[count];
        for (int i = 0; i < count; i++)
        {
            ids[i] = i + 1;
            nests[i] = rng.NextFloat2(-halfExtent, halfExtent);
        }
        return TransitNetwork.BuildFromColonies(
            ids, nests, 100f, 16, poleSpacing, 14f, 2f, 3.5f,
            _ => true, _ => 10f, _ => 0f);
    }

    [Test]
    public void DegenerateCounts_HandleZeroOneTwoAndThreeStops()
    {
        var n0 = BuildRandom(1, 0);
        Assert.AreEqual(0, n0.StopCount);
        Assert.AreEqual(0, n0.SpanCount);
        Assert.IsFalse(n0.HasLoop);

        var n1 = BuildRandom(2, 1);
        Assert.AreEqual(1, n1.StopCount);
        Assert.AreEqual(0, n1.SpanCount);
        Assert.IsFalse(n1.HasLoop);

        var n2 = BuildRandom(3, 2);
        Assert.AreEqual(2, n2.StopCount);
        Assert.IsTrue(n2.HasLoop);
        Assert.Greater(n2.TotalLength, 0f);
        AssertAllStopsVisitedOnce(n2, 2);

        var n3 = BuildRandom(4, 3);
        Assert.AreEqual(3, n3.StopCount);
        Assert.IsTrue(n3.HasLoop);
        AssertAllStopsVisitedOnce(n3, 3);
        AssertNoSelfIntersections(n3);
    }

    [Test]
    public void TwentyRandomStops_VisitEveryStopOnceWithZeroCrossings()
    {
        for (int seed = 10; seed < 15; seed++)
        {
            var net = BuildRandom(seed, 20, 10000f, 500f);
            Assert.AreEqual(20, net.StopCount);
            Assert.IsTrue(net.HasLoop);
            AssertAllStopsVisitedOnce(net, 20);
            AssertNoSelfIntersections(net);
        }
    }

    [Test]
    public void CollinearStops_VisitEveryStopOnceInMonotonicOrder()
    {
        var ids = new[] { 1, 2, 3, 4, 5, 6 };
        var pts = new float2[]
        {
            new(0f, 0f), new(500f, 0f), new(-300f, 0f), new(200f, 0f), new(800f, 0f), new(-600f, 0f)
        };
        int[] order = TransitNetwork.BuildSimpleCycleOrder(pts);
        Assert.AreEqual(6, order.Length);
        var seen = new HashSet<int>(order);
        Assert.AreEqual(6, seen.Count);

        // Verify strictly monotonic x along the forward chain (axis sign depends on tie-break).
        float sign = math.sign(pts[order[1]].x - pts[order[0]].x);
        Assert.AreNotEqual(0f, sign);
        for (int i = 1; i < order.Length - 1; i++)
            Assert.Greater((pts[order[i + 1]].x - pts[order[i]].x) * sign, 0f);

        var net = TransitNetwork.BuildFromColonies(
            ids, pts, 0f, 1, 100f, 14f, 2f, 3.5f,
            _ => true, _ => 5f, _ => 0f);
        AssertAllStopsVisitedOnce(net, 6);
    }

    [Test]
    public void ArcLengthLookupAndCatenaryEndpointsMatchMenuCatenaryMath()
    {
        var net = BuildRandom(42, 6, 800f, 100f);
        for (int i = 0; i < net.SpanCount; i++)
        {
            ref readonly TransitNetwork.Span span = ref net.GetSpan(i);
            Assert.LessOrEqual(Vector2.Distance(
                new Vector2(span.Start.x, span.Start.z),
                new Vector2(span.End.x, span.End.z)), 100.01f);

            Vector3 p0 = span.Evaluate(0f);
            Vector3 pMid = span.Evaluate(0.5f);
            Vector3 p1 = span.Evaluate(1f);
            Assert.AreEqual(span.Start, p0);
            Assert.AreEqual(span.End, p1);
            Assert.AreEqual(MenuCatenaryMath.Evaluate(span.Start, span.End, span.Sag, 0.5f), pMid);

            float arcMid = span.StartArc + span.Length * 0.5f;
            net.LocateArc(arcMid, out int foundSpan, out float u);
            Assert.AreEqual(i, foundSpan);
            Assert.AreEqual(0.5f, u, 1e-4f);
            Assert.Less(Vector3.Distance(net.EvaluateArc(arcMid), pMid), 1e-3f);
        }
    }

    [Test]
    public void ChooseSquare_StaysInBoundsRespectsSpacingAndRejectsInvalidTerrain()
    {
        const float half = 10000f;
        const float spacing = 250f;
        var sites = new float2[24];
        sites[0] = float2.zero;

        // Reject water/mountain band x in [-1000, -500] and y < -8000.
        int placed = ColonySites.ChooseSquare(sites, 1, 23, 1234, half, spacing, 64, p =>
        {
            if (p.x >= -1000f && p.x <= -500f) return -1f;
            if (p.y < -8000f) return -1f;
            return 1f;
        });

        Assert.AreEqual(23, placed);
        for (int i = 1; i <= placed; i++)
        {
            float2 p = sites[i];
            Assert.GreaterOrEqual(p.x, -half);
            Assert.LessOrEqual(p.x, half);
            Assert.GreaterOrEqual(p.y, -half);
            Assert.LessOrEqual(p.y, half);
            Assert.IsFalse(p.x >= -1000f && p.x <= -500f);
            Assert.GreaterOrEqual(p.y, -8000f);
            for (int j = 0; j < i; j++)
                Assert.GreaterOrEqual(math.distance(p, sites[j]), spacing - 1e-3f);
        }
    }

    [Test]
    public void OverheadLineMeshBuilder_ProducesValidWireAndPoleMeshes()
    {
        var pts = new Vector3[12];
        MenuCatenaryMath.SampleLine(Vector3.zero, new Vector3(0f, 0f, 100f), 3.5f, pts);
        Mesh wire = OverheadLineMeshBuilder.BuildOverheadWireMesh(pts, 0.06f, 5).ToMesh("TestWire");
        try
        {
            AssertValidMesh(wire);
        }
        finally
        {
            Object.DestroyImmediate(wire);
        }

        Mesh pole = OverheadLineMeshBuilder.BuildSupportPole(14f, true, 0.5f).ToMesh("TestPole");
        try
        {
            AssertValidMesh(pole);
        }
        finally
        {
            Object.DestroyImmediate(pole);
        }
    }

    [Test]
    public void LineHeightMultiplier_RaisesLinePolesFourTimesAndDropsAtStops()
    {
        var ids = new[] { 1, 2 };
        var nests = new float2[] { new(0f, 0f), new(500f, 0f) };
        var net = TransitNetwork.BuildFromColonies(
            ids, nests, 0f, 1, 100f, 14f, 2f, 3.5f,
            _ => true, _ => 10f, _ => 0f, lineHeightMultiplier: 4f);

        Assert.AreEqual(56f, net.LinePoleHeight, 1e-3f);
        Assert.Greater(net.PoleCount, 2);

        int stopPoles = 0, linePoles = 0;
        for (int i = 0; i < net.PoleCount; i++)
        {
            ref readonly TransitNetwork.Pole pole = ref net.GetPole(i);
            if (pole.IsStopPole)
            {
                Assert.AreEqual(14f, pole.Height, 1e-3f);
                Assert.AreEqual(24f, pole.WireAnchor.y, 1e-3f);
                stopPoles++;
            }
            else
            {
                Assert.AreEqual(56f, pole.Height, 1e-3f);
                Assert.AreEqual(66f, pole.WireAnchor.y, 1e-3f);
                linePoles++;
            }
        }
        Assert.AreEqual(2, stopPoles);
        Assert.Greater(linePoles, 0);

        // First span ramps up from stop (24) to line (66); last forward span descends back to stop (24).
        ref readonly TransitNetwork.Span first = ref net.GetSpan(0);
        Assert.AreEqual(24f, first.Start.y, 1e-3f);
        Assert.AreEqual(66f, first.End.y, 1e-3f);

        // Short edge (<= poleSpacing) has no intermediate poles and stays at stop height.
        var shortNet = TransitNetwork.BuildFromColonies(
            ids, new float2[] { new(0f, 0f), new(80f, 0f) }, 0f, 1, 100f, 14f, 2f, 3.5f,
            _ => true, _ => 10f, _ => 0f, lineHeightMultiplier: 4f);
        Assert.AreEqual(2, shortNet.PoleCount);
        Assert.AreEqual(24f, shortNet.GetSpan(0).Start.y, 1e-3f);
        Assert.AreEqual(24f, shortNet.GetSpan(0).End.y, 1e-3f);
    }

    [Test]
    public void UpdatePoleGroundY_MovesPoleStopAndSpansWithoutChangingArcLength()
    {
        var ids = new[] { 1, 2 };
        var nests = new float2[] { new(0f, 0f), new(300f, 0f) };
        var net = TransitNetwork.BuildFromColonies(
            ids, nests, 0f, 1, 100f, 14f, 2f, 3.5f,
            _ => true, _ => 10f, _ => 0f, lineHeightMultiplier: 4f);

        float lengthBefore = net.TotalLength;
        Assert.IsTrue(net.UpdatePoleGroundY(0, 42f, 0f));
        Assert.AreEqual(lengthBefore, net.TotalLength, 1e-4f);
        Assert.AreEqual(42f, net.GetPole(0).BasePosition.y, 1e-3f);
        Assert.AreEqual(56f, net.GetPole(0).WireAnchor.y, 1e-3f);
        Assert.AreEqual(42f, net.GetStop(0).Position.y, 1e-3f);

        for (int s = 0; s < net.SpanCount; s++)
        {
            ref readonly TransitNetwork.Span span = ref net.GetSpan(s);
            if (span.StartPole == 0) Assert.AreEqual(56f, span.Start.y, 1e-3f);
            if (span.EndPole == 0) Assert.AreEqual(56f, span.End.y, 1e-3f);
        }
        Assert.IsFalse(net.UpdatePoleGroundY(0, 42f, 0f));
    }

    [Test]
    public void FromContract_PreservesSavedStopHeightWhenGroundSampleIsMissing()
    {
        var save = new TransitSave
        {
            version = TransitSave.CurrentVersion,
            seeded = true,
            stops = new[]
            {
                new TransitStopSave { colonyId = 1, x = 0f, y = 37.5f, z = 0f, loopOrder = 0 },
                new TransitStopSave { colonyId = 2, x = 300f, y = 51.25f, z = 0f, loopOrder = 1 },
            }
        };

        var net = TransitNetwork.FromContract(save, 100f, 14f, 2f, 3.5f, _ => 0f, _ => float.MinValue, 4f);
        Assert.AreEqual(37.5f, net.GetStop(0).Position.y, 1e-3f);
        Assert.AreEqual(51.25f, net.GetStop(1).Position.y, 1e-3f);
        Assert.AreEqual(51.5f, net.GetPole(0).WireAnchor.y, 1e-3f);
    }

    [Test]
    public void UnderwaterPole_ExtendsToSeabedWhileKeepingWireAndStopAboveWater()
    {
        var ids = new[] { 1, 2 };
        var nests = new float2[] { new(0f, 0f), new(400f, 0f) };
        const float waterY = 0f;
        const float seabedY = -22f;
        const float embed = 30f;

        var net = TransitNetwork.BuildFromColonies(
            ids, nests, 0f, 1, 100f, 14f, 2f, 3.5f,
            _ => true,
            xz => (xz.x > 50f && xz.x < 350f) ? seabedY : 10f,
            _ => waterY,
            lineHeightMultiplier: 4f,
            poleEmbedDepth: embed);

        Assert.AreEqual(embed, net.PoleEmbedDepth, 1e-3f);
        Assert.AreEqual(10f, net.GetStop(0).Position.y, 1e-3f);
        Assert.AreEqual(10f - embed, net.GetPole(0).BasePosition.y, 1e-3f);

        bool foundUnderwater = false;
        for (int i = 0; i < net.PoleCount; i++)
        {
            ref readonly TransitNetwork.Pole pole = ref net.GetPole(i);
            if (pole.IsStopPole) continue;
            foundUnderwater = true;
            Assert.AreEqual(seabedY - embed, pole.BasePosition.y, 1e-3f);
            Assert.AreEqual(waterY + 1f + 56f, pole.WireAnchor.y, 1e-3f);
            Assert.AreEqual(pole.WireAnchor.y - pole.BasePosition.y, pole.Height, 1e-3f);
        }
        Assert.IsTrue(foundUnderwater);

        // Deeper seabed update pulls the pole foot further down without dropping the wire anchor into water.
        Assert.IsTrue(net.UpdatePoleGroundY(2, -40f, waterY));
        Assert.AreEqual(-40f - embed, net.GetPole(2).BasePosition.y, 1e-3f);
        Assert.AreEqual(waterY + 1f + 56f, net.GetPole(2).WireAnchor.y, 1e-3f);
    }

    private static void AssertValidMesh(Mesh mesh)
    {
        Assert.Greater(mesh.vertexCount, 0);
        int[] tris = mesh.triangles;
        Assert.Greater(tris.Length, 0);
        Assert.AreEqual(0, tris.Length % 3);
        foreach (int idx in tris)
            Assert.IsTrue(idx >= 0 && idx < mesh.vertexCount, $"Triangle index {idx} out of range [0, {mesh.vertexCount})");
        foreach (Vector3 v in mesh.vertices)
            Assert.IsTrue(math.all(math.isfinite(new float3(v.x, v.y, v.z))));
    }

    private static void AssertAllStopsVisitedOnce(TransitNetwork net, int expected)
    {
        var ids = new HashSet<int>();
        for (int i = 0; i < net.StopCount; i++)
            Assert.IsTrue(ids.Add(net.GetStop(i).ColonyId));
        Assert.AreEqual(expected, ids.Count);
    }

    private static void AssertNoSelfIntersections(TransitNetwork net)
    {
        var pts = new float2[net.StopCount];
        var order = new int[net.StopCount];
        for (int i = 0; i < net.StopCount; i++)
        {
            pts[i] = net.GetStop(i).XZ;
            order[i] = i;
        }
        Assert.IsFalse(TransitNetwork.HasSelfIntersection(pts, order));
    }
}
