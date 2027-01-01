using NUnit.Framework;
using Unity.Mathematics;
using TheRavine.Extensions;
using TheRavine.Generator;

[Category("Core")]
public class GrassTrampleFieldTests
{
    private static GrassTrampleField Create(int capacity)
    {
        var field = new GrassTrampleField(null, new GrassTrampleSettings { stampCapacity = capacity });
        field.Recenter(Position2Int.Pack(1, 1));
        return field;
    }

    [Test]
    public void StampsBeforeFirstRecenterAreDropped()
    {
        var field = new GrassTrampleField(null, new GrassTrampleSettings { stampCapacity = 8 });
        try
        {
            field.Stamp(new float2(10f, 10f), 1f, 0.5f);
            Assert.AreEqual(0, field.StampCount);
        }
        finally
        {
            field.Dispose();
        }
    }

    [Test]
    public void OnlyStampsInsideTheWindowAreKept()
    {
        var field = Create(8);
        try
        {
            field.Stamp(new float2(100f, 100f), 1f, 0.5f);
            field.Stamp(new float2(5000f, 100f), 1f, 0.5f);
            field.Stamp(new float2(-300f, -300f), 1f, 0.5f);
            Assert.AreEqual(1, field.StampCount);
        }
        finally
        {
            field.Dispose();
        }
    }

    [Test]
    public void StampBoundsIsEmptyBeforeRecenter()
    {
        var field = new GrassTrampleField(null, new GrassTrampleSettings { stampCapacity = 8 });
        try
        {
            float4 b = field.StampBounds;
            Assert.Greater(b.x, b.z);
            Assert.Greater(b.y, b.w);
        }
        finally
        {
            field.Dispose();
        }
    }

    [Test]
    public void PointOutsideStampBoundsIsNeverStamped()
    {
        var field = Create(64);
        try
        {
            float4 b = field.StampBounds;
            float2[] outside =
            {
                new float2(b.x - 0.01f, 100f), new float2(100f, b.y - 0.01f),
                new float2(b.z + 0.01f, 100f), new float2(100f, b.w + 0.01f),
                new float2(b.x - 50f, b.w + 50f)
            };
            for (int i = 0; i < outside.Length; i++) field.Stamp(outside[i], 100f, 0.5f);
            Assert.AreEqual(0, field.StampCount);

            field.Stamp(new float2(b.x + 0.01f, b.y + 0.01f), 100f, 0.5f);
            field.Stamp(new float2(b.z - 0.01f, b.w - 0.01f), 100f, 0.5f);
            Assert.AreEqual(2, field.StampCount);
        }
        finally
        {
            field.Dispose();
        }
    }

    [Test]
    public void OverflowIsDroppedAtCapacity()
    {
        var field = Create(4);
        try
        {
            for (int i = 0; i < 10; i++) field.Stamp(new float2(100f + i, 100f), 1f, 0.5f);
            Assert.AreEqual(4, field.StampCount);
        }
        finally
        {
            field.Dispose();
        }
    }

    [Test]
    [Category("Performance")]
    public void StampingDoesNotAllocate()
    {
        var field = Create(4096);
        try
        {
            AllocationAssert.Zero(() =>
            {
                field.Stamp(new float2(100f, 100f), 1f, 0.5f);
                field.StampCreature(new float2(120f, 90f), new float2(2f, 1f), 100f, 0.016f);
            }, 64, "GrassTrampleField.Stamp");
        }
        finally
        {
            field.Dispose();
        }
    }

    [Test]
    public void WindowFollowsRecenter()
    {
        var field = Create(8);
        try
        {
            Assert.AreEqual(new float2(0f, 0f), field.Origin);
            field.Recenter(Position2Int.Pack(2, 1));
            Assert.AreEqual(new float2(MapGenerator.chunkSize, 0f), field.Origin);
        }
        finally
        {
            field.Dispose();
        }
    }
}
