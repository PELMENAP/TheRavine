using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using TheRavine.Generator;

public class CloudFieldTests
{
    private const float Radius = 10000f;
    private const int Storms = 4;

    private NativeArray<float2> _shapes;
    private NativeArray<CloudStorm> _storms;

    [SetUp]
    public void Create()
    {
        _shapes = new NativeArray<float2>(CloudMeshBuilder.ArchetypeCount, Allocator.Persistent);
        for (int i = 0; i < _shapes.Length; i++) _shapes[i] = new float2(0.3f, 0.3f);
        _storms = new NativeArray<CloudStorm>(Storms, Allocator.Persistent);
    }

    [TearDown]
    public void Release()
    {
        _shapes.Dispose();
        _storms.Dispose();
    }

    private static CloudFieldInput Input(float3 eye, double2 offset) => new()
    {
        Offset = offset,
        Eye = eye,
        Cover = 0.46f,
        Clumping = 0.85f,
        Size = 0.75f,
        Wisps = 0.35f,
        LowY = 1000f,
        MiddleY = 2000f,
        LowThickness = 600f,
        MiddleThickness = 500f,
        CloudSpread = 1.4f,
        StormScale = 1.5f,
        StormHeight = 1400f
    };

    private static Dictionary<float3, CloudInstance> ByPlace(CloudField field)
    {
        var found = new Dictionary<float3, CloudInstance>();
        for (int i = 0; i < field.Count; i++) found[field.Instances[i].Place.xyz] = field.Instances[i];
        return found;
    }

    [Test]
    public void CloudsKeepTheirPlaceAndLookWhileTheCameraMoves()
    {
        using var near = new CloudField(Radius, Storms, _shapes);
        using var moved = new CloudField(Radius, Storms, _shapes);
        double2 offset = new double2(123456.5, -98765.25);
        CloudFieldInput a = Input(new float3(0f, 50f, 0f), offset);
        CloudFieldInput b = Input(new float3(1700f, 300f, -900f), offset);
        near.Build(in a, _storms, 0);
        moved.Build(in b, _storms, 0);

        Dictionary<float3, CloudInstance> before = ByPlace(near);
        int common = 0;
        for (int i = 0; i < moved.Count; i++)
        {
            CloudInstance cloud = moved.Instances[i];
            if (!before.TryGetValue(cloud.Place.xyz, out CloudInstance same)) continue;
            common++;
            Assert.AreEqual(same.Place, cloud.Place);
            Assert.AreEqual(same.Shape, cloud.Shape);
        }
        Assert.Greater(common, near.Count / 2);
    }

    [Test]
    public void ACloudHasNoSizeAtTheFieldEdge()
    {
        Assert.AreEqual(0f, CloudField.EdgeScale(Radius, Radius), 1e-6f);
        Assert.AreEqual(0f, CloudField.EdgeScale(Radius * 1.2f, Radius), 1e-6f);
        Assert.AreEqual(1f, CloudField.EdgeScale(Radius * 0.5f, Radius), 1e-6f);
    }

    [Test]
    public void TheFullestSkyStaysWithinTheBuffer()
    {
        using var field = new CloudField(Radius, Storms, _shapes);
        for (int i = 0; i < Storms; i++)
            _storms[i] = new CloudStorm { Position = new float2(i * 5000f, 0f), Radius = 1092f, Envelope = 1f, Seed = (uint)i };
        CloudFieldInput input = Input(new float3(77f, 0f, -31f), double2.zero);
        input.Cover = 1f;
        input.Wisps = 1f;
        field.Build(in input, _storms, Storms);

        Assert.Greater(field.Count, 0);
        Assert.LessOrEqual(field.Count, field.Capacity);
        Assert.AreEqual(field.Count, field.LodCount(0) + field.LodCount(1) + field.LodCount(2));
    }

    [Test]
    public void AStormIsAClusterAndFairCloudsLeaveItsFootprint()
    {
        using var field = new CloudField(Radius, Storms, _shapes);
        _storms[0] = new CloudStorm { Position = new float2(2000f, 0f), Radius = 1000f, Envelope = 1f, Darkness = 0.8f, Seed = 7u };
        CloudFieldInput input = Input(float3.zero, double2.zero);
        field.Build(in input, _storms, 1);

        float footprint = CloudField.StormRadius(1000f, 1f, input.CloudSpread, input.StormScale);
        int storm = 0;
        for (int i = 0; i < field.Count; i++)
        {
            CloudInstance cloud = field.Instances[i];
            float distance = math.distance(cloud.Place.xz, _storms[0].Position);
            if (cloud.Shape.w < 0f)
            {
                Assert.Greater(distance, footprint * 0.8f);
                continue;
            }
            storm++;
            Assert.LessOrEqual(distance + cloud.Place.w * 0.5f, footprint * 1.001f);
        }
        Assert.AreEqual(3, storm);

        _storms[0] = new CloudStorm { Position = new float2(2000f, 0f), Radius = 1000f, Envelope = 0f, Seed = 7u };
        field.Build(in input, _storms, 1);
        for (int i = 0; i < field.Count; i++) Assert.Less(field.Instances[i].Shape.w, 0f);
    }

    [Test]
    public void RebuildingDoesNotAllocate()
    {
        using var field = new CloudField(Radius, Storms, _shapes);
        _storms[0] = new CloudStorm { Position = float2.zero, Radius = 800f, Envelope = 1f, Seed = 3u };
        CloudFieldInput input = Input(float3.zero, double2.zero);
        NativeArray<CloudStorm> storms = _storms;
        AllocationAssert.Zero(() => field.Build(in input, storms, 1), 20, "CloudField.Build");
    }

    [Test]
    public void TheCirrusOffsetWrapsBeforeItBecomesAFloat()
    {
        double2 offset = new double2(3.5e7, -1.25e7);
        float2 shift = CloudField.CirrusShift(offset);
        Assert.That(shift.x, Is.InRange(0f, CloudField.CirrusPeriod));
        Assert.That(shift.y, Is.InRange(0f, CloudField.CirrusPeriod));

        double2 axis = math.normalize((double2)CloudField.CirrusAxis);
        float2 next = CloudField.CirrusShift(offset + axis * CloudField.CirrusPeriod);
        Assert.AreEqual(shift.y, next.y, 0.1f);
        Assert.AreEqual(0f, math.abs(math.frac((next.x - shift.x) / CloudField.CirrusPeriod + 0.5f) - 0.5f), 1e-4f);
    }
}
