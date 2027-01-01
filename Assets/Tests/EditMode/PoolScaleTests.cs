using NUnit.Framework;
using UnityEngine;
using TheRavine.ObjectControl;

[Category("Core")]
public class PoolScaleTests
{
    private GameObject host;
    private GameObject prefab;
    private PoolManager manager;

    [SetUp]
    public void SetUp()
    {
        host = new GameObject("host");
        prefab = new GameObject("prefab");
        prefab.transform.localScale = new Vector3(2f, 3f, 4f);
        manager = new PoolManager(host.transform);
    }

    [TearDown]
    public void TearDown()
    {
        manager.Dispose();
        Object.DestroyImmediate(host);
        Object.DestroyImmediate(prefab);
    }

    [Test]
    public void ReleasingDuringGrowthCancelsBeforeReuse()
    {
        var motion = new ObjectViewMotion(new ObjectViewMotionSettings { budget = 1 }, null);
        var pool = manager.Register(1, prefab);
        var next = manager.Register(2, prefab);
        pool.Released += motion.Cancel;
        var item = pool.Get(Vector3.zero);
        Assert.IsTrue(motion.Grow(item, 42, 1, next, Vector3.zero, Vector3.one * 2f));
        motion.CancelView(43);
        Assert.AreEqual(1, motion.ActiveCount);
        pool.Release(item);
        Assert.AreEqual(0, motion.ActiveCount);
        var reused = pool.Get(Vector3.right);
        Assert.AreSame(item, reused);
        motion.CancelView(42);
        Assert.IsTrue(reused.IsActive);
        Assert.AreEqual(Vector3.right, reused.Transform.position);
        Assert.AreEqual(reused.BaseScale, reused.Transform.localScale);
    }

    [Test]
    public void ReusedObjectComesBackAtItsBaseScale()
    {
        PoolManager.Pool pool = manager.Register(1, prefab);
        PooledObject first = pool.Get(Vector3.zero);
        first.Transform.localScale = new Vector3(0.1f, 9f, 0.1f);
        pool.Release(first);

        PooledObject second = pool.Get(Vector3.one);

        Assert.AreSame(first, second);
        Assert.AreEqual(new Vector3(2f, 3f, 4f), second.Transform.localScale);
        Assert.AreEqual(new Vector3(2f, 3f, 4f), second.BaseScale);
    }

    [Test]
    public void FirstActiveFollowsGetAndRelease()
    {
        PoolManager.Pool pool = manager.Register(1, prefab);
        Assert.IsFalse(pool.TryGetFirstActive(out _));

        PooledObject a = pool.Get(Vector3.zero);
        PooledObject b = pool.Get(Vector3.one);
        Assert.IsTrue(pool.TryGetFirstActive(out PooledObject first));
        Assert.AreSame(a, first);

        pool.Release(a);
        Assert.IsTrue(pool.TryGetFirstActive(out first));
        Assert.AreSame(b, first);

        pool.Release(b);
        Assert.IsFalse(pool.TryGetFirstActive(out _));
        Assert.AreEqual(0, pool.ActiveCount);
    }

    [Test]
    public void DisposingPoolsRetiresActiveAndInactiveObjectsAndAllowsLateRelease()
    {
        var pool = manager.Register(1, prefab, 2);
        var item = pool.Get(Vector3.one);
        manager.Register(2, prefab).Move(item, Vector3.zero);
        Assert.AreEqual(Vector3.one, item.Position);
        manager.Dispose();
        pool.Release(item);
        Assert.IsFalse(item.IsActive);
        Assert.IsFalse(pool.TryGetFirstActive(out _));
        pool.Prewarm(1);
        Assert.IsNull(pool.Get(Vector3.zero));
        Assert.AreEqual(0, pool.InactiveCount);
        Assert.AreEqual(0, host.transform.childCount);
    }

    [Test]
    public void DoubleReleaseIsIgnored()
    {
        PoolManager.Pool pool = manager.Register(1, prefab);
        PooledObject a = pool.Get(Vector3.zero);
        PooledObject b = pool.Get(Vector3.one);

        pool.Release(a);
        pool.Release(a);

        Assert.AreEqual(1, pool.ActiveCount);
        Assert.IsTrue(pool.TryGetFirstActive(out PooledObject first));
        Assert.AreSame(b, first);
    }
}
