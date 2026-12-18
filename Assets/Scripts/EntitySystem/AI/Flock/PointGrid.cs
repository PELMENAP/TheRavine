using Unity.Collections;
using Unity.Mathematics;

public interface IGridPoints
{
    bool TryGet(int index, out float2 position);
}

public static class PointGrid
{
    public static void Build<T>(ref T points, NativeArray<int> cellEnd, NativeArray<int> items, NativeArray<int> bucketOf,
        int count, int mask, float invCell) where T : struct, IGridPoints
    {
        int buckets = mask + 1;
        for (int b = 0; b <= buckets; b++) cellEnd[b] = 0;

        for (int i = 0; i < count; i++)
        {
            if (!points.TryGet(i, out float2 p)) { bucketOf[i] = -1; continue; }
            int2 c = (int2)math.floor(p * invCell);
            int  b = BoidHash.Bucket(c, mask);
            bucketOf[i] = b;
            cellEnd[b + 1]++;
        }

        for (int b = 0; b < buckets; b++) cellEnd[b + 1] += cellEnd[b];

        for (int i = 0; i < count; i++)
        {
            int b = bucketOf[i];
            if (b < 0) continue;
            items[cellEnd[b]++] = i;
        }
    }
}
