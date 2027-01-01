using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace TheRavine.ObjectControl
{
    public sealed class PooledObject
    {
        public readonly GameObject GameObject;
        public readonly Transform Transform;
        public readonly PoolManager.Pool Owner;
        private readonly IPlaceable placeable;

        public Vector3 Position { get; private set; }
        public Vector3 BaseScale { get; }
        public bool IsActive { get; internal set; }
        internal int ActiveIndex = -1;

        internal PooledObject(GameObject gameObject, PoolManager.Pool owner)
        {
            GameObject = gameObject;
            Transform = gameObject.transform;
            Owner = owner;
            BaseScale = Transform.localScale;
            placeable = gameObject.GetComponent<IPlaceable>();
            gameObject.SetActive(false);
        }

        internal void Place(Vector3 position)
        {
            Position = position;
            Transform.position = position;
            placeable?.Place(SeedOf(position));
        }

        public static int SeedOf(Vector3 position) =>
            (int)(math.hash(new float3(position.x, position.y, position.z)) & 0x7FFFFFFFu);
    }

    public sealed class PoolManager : IDisposable
    {
        public sealed class Pool
        {
            public readonly int Id;
            private readonly GameObject prefab;
            private readonly Transform holder;
            private readonly Stack<PooledObject> inactive;
            private readonly List<PooledObject> active;
            private bool retired;

            public event Action<PooledObject> Released;
            public int ActiveCount { get; private set; }
            public int InactiveCount => inactive.Count;

            internal Pool(int id, GameObject prefab, Transform holder, int capacity)
            {
                Id = id;
                this.prefab = prefab;
                this.holder = holder;
                inactive = new Stack<PooledObject>(math.max(capacity, 4));
                active = new List<PooledObject>(math.max(capacity, 4));
            }

            public bool TryGetFirstActive(out PooledObject obj)
            {
                obj = active.Count > 0 ? active[0] : null;
                return obj != null;
            }

            public void Prewarm(int count)
            {
                if (retired) return;
                for (int i = inactive.Count; i < count; i++)
                    inactive.Push(Create());
            }

            public PooledObject Get(Vector3 position)
            {
                if (retired) return null;
                PooledObject obj = inactive.Count > 0 ? inactive.Pop() : Create();
                obj.Transform.localScale = obj.BaseScale;
                obj.Place(position);
                obj.IsActive = true;
                obj.ActiveIndex = active.Count;
                active.Add(obj);
                obj.GameObject.SetActive(true);
                ActiveCount++;
                return obj;
            }

            public void Move(PooledObject obj, Vector3 position)
            {
                if (obj == null || !obj.IsActive || obj.Owner != this) return;
                obj.Place(position);
            }

            public void Release(PooledObject obj)
            {
                if (obj == null || !obj.IsActive || obj.Owner != this) return;
                int last = active.Count - 1;
                PooledObject moved = active[last];
                active[obj.ActiveIndex] = moved;
                moved.ActiveIndex = obj.ActiveIndex;
                active.RemoveAt(last);
                obj.ActiveIndex = -1;
                obj.IsActive = false;
                Released?.Invoke(obj);
                obj.GameObject.SetActive(false);
                inactive.Push(obj);
                ActiveCount--;
            }

            internal void Retire()
            {
                retired = true;
                foreach (var obj in active)
                {
                    obj.IsActive = false;
                    obj.ActiveIndex = -1;
                }
                active.Clear();
                inactive.Clear();
                ActiveCount = 0;
                if (holder == null) return;
                holder.gameObject.SetActive(false);
                if (Application.isPlaying) UnityEngine.Object.Destroy(holder.gameObject);
                else UnityEngine.Object.DestroyImmediate(holder.gameObject);
            }

            private PooledObject Create() =>
                new(UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity, holder), this);
        }

        private readonly Transform parent;
        private readonly Dictionary<int, Pool> pools = new();

        public PoolManager(Transform parent) => this.parent = parent;

        public Pool Register(int id, GameObject prefab, int prewarm = 0)
        {
            if (pools.TryGetValue(id, out Pool pool))
            {
                pool.Prewarm(prewarm);
                return pool;
            }
            if (prefab == null) return null;

            GameObject holder = new(prefab.name + " pool");
            holder.transform.SetParent(parent, false);

            pool = new Pool(id, prefab, holder.transform, prewarm);
            pools.Add(id, pool);
            pool.Prewarm(prewarm);
            return pool;
        }

        public bool TryGetPool(int id, out Pool pool) => pools.TryGetValue(id, out pool);

        public PooledObject Get(int id, Vector3 position) =>
            pools.TryGetValue(id, out Pool pool) ? pool.Get(position) : null;

        public void Release(int id, PooledObject obj)
        {
            if (obj != null && pools.TryGetValue(id, out Pool pool))
                pool.Release(obj);
        }

        public void Dispose()
        {
            foreach (var pool in pools.Values) pool.Retire();
            pools.Clear();
        }
    }
}
