using NUnit.Framework;
using Unity.Mathematics;

[Category("Core")]
public class NativeColumnTests
{
    [Test]
    public void NewColumnHoldsTheResetValueInEveryElement()
    {
        var zero = new NativeColumn<int>(3, 2);
        var custom = new NativeColumn<byte>(3, 2, byte.MaxValue);
        try
        {
            Assert.AreEqual(3, zero.Rows);
            Assert.AreEqual(2, zero.Stride);
            Assert.AreEqual(6, zero.Array.Length);
            for (int i = 0; i < 6; i++)
            {
                Assert.AreEqual(0, zero[i]);
                Assert.AreEqual(byte.MaxValue, custom[i]);
            }
        }
        finally
        {
            zero.Dispose();
            custom.Dispose();
        }
    }

    [Test]
    public void RowCountIsAtLeastOne()
    {
        var column = new NativeColumn<float>(0);
        try
        {
            Assert.AreEqual(1, column.Rows);
            Assert.AreEqual(1, column.Array.Length);
        }
        finally
        {
            column.Dispose();
        }
    }

    [Test]
    public void SwapBackMovesTheLastRowAndResetsIt()
    {
        var column = new NativeColumn<int>(4, 2);
        try
        {
            for (int r = 0; r < 4; r++)
            {
                column[column.Start(r)] = 10 * (r + 1);
                column[column.Start(r) + 1] = 10 * (r + 1) + 1;
            }

            column.RemoveSwapBack(1, 3);

            Assert.AreEqual(10, column[0]);
            Assert.AreEqual(40, column[2]);
            Assert.AreEqual(41, column[3]);
            Assert.AreEqual(30, column[4]);
            Assert.AreEqual(0, column[6]);
            Assert.AreEqual(0, column[7]);
        }
        finally
        {
            column.Dispose();
        }
    }

    [Test]
    public void RemovingTheLastRowOnlyResetsIt()
    {
        var column = new NativeColumn<float4>(3);
        try
        {
            for (int r = 0; r < 3; r++) column[r] = new float4(r + 1);

            column.RemoveSwapBack(2, 2);

            Assert.AreEqual(new float4(1f), column[0]);
            Assert.AreEqual(new float4(2f), column[1]);
            Assert.AreEqual(float4.zero, column[2]);
        }
        finally
        {
            column.Dispose();
        }
    }

    [Test]
    public void VacatedRowsTakeTheCustomResetValueNotDefault()
    {
        var column = new NativeColumn<ushort>(3, 4, ushort.MaxValue);
        try
        {
            for (int i = 0; i < 12; i++) column[i] = (ushort)i;

            column.RemoveSwapBack(0, 2);

            for (int i = 0; i < 4; i++)
            {
                Assert.AreEqual(8 + i, column[i]);
                Assert.AreEqual(ushort.MaxValue, column[8 + i]);
            }
            Assert.AreEqual(4, column[4]);

            column.ResetRow(1);
            for (int i = 4; i < 8; i++) Assert.AreEqual(ushort.MaxValue, column[i]);
        }
        finally
        {
            column.Dispose();
        }
    }

    [Test]
    public void OutOfRangeRowsAreIgnored()
    {
        var column = new NativeColumn<int>(2);
        try
        {
            column[0] = 5;
            column[1] = 6;
            column.RemoveSwapBack(0, 9);
            column.RemoveSwapBack(-1, 1);
            column.ResetRow(7);
            column.CopyRow(0, 9);
            Assert.AreEqual(5, column[0]);
            Assert.AreEqual(6, column[1]);
        }
        finally
        {
            column.Dispose();
        }
    }

    [Test]
    public void EnsureCapacityGrowsByDoublingKeepsContentsAndFillsNewRowsWithTheResetValue()
    {
        var column = new NativeColumn<byte>(3, 2, byte.MaxValue);
        try
        {
            for (int i = 0; i < 6; i++) column[i] = (byte)(i + 1);

            column.EnsureCapacity(4);

            Assert.AreEqual(6, column.Rows);
            Assert.AreEqual(12, column.Array.Length);
            for (int i = 0; i < 6; i++) Assert.AreEqual(i + 1, column[i]);
            for (int i = 6; i < 12; i++) Assert.AreEqual(byte.MaxValue, column[i]);

            column.EnsureCapacity(2);
            Assert.AreEqual(6, column.Rows);

            column.EnsureCapacity(40);
            Assert.AreEqual(40, column.Rows);
            Assert.AreEqual(6, column[5]);
            Assert.AreEqual(byte.MaxValue, column[79]);
        }
        finally
        {
            column.Dispose();
        }
    }

    [Test]
    public void DisposeIsIdempotentAndReleasesTheArray()
    {
        var column = new NativeColumn<int>(4);
        Assert.IsTrue(column.IsCreated);
        column.Dispose();
        Assert.IsFalse(column.IsCreated);
        Assert.DoesNotThrow(column.Dispose);
    }

    [Test]
    public void ArrayExposesTheStorageThatJobsIndexDirectly()
    {
        var column = new NativeColumn<int>(3, 2);
        try
        {
            var array = column.Array;
            array[5] = 77;
            Assert.AreEqual(77, column[column.Start(2) + 1]);

            column.RemoveSwapBack(0, 2);
            Assert.AreEqual(77, array[1]);
        }
        finally
        {
            column.Dispose();
        }
    }

    [Test]
    [Category("Performance")]
    public void SwapBackAndRowResetDoNotAllocate()
    {
        var column = new NativeColumn<ushort>(64, 32, ushort.MaxValue);
        try
        {
            AllocationAssert.Zero(() =>
            {
                column.RemoveSwapBack(3, 60);
                column.RemoveSwapBack(10, 10);
                column.ResetRow(5);
            }, 200, "NativeColumn swap-back");
        }
        finally
        {
            column.Dispose();
        }
    }
}
