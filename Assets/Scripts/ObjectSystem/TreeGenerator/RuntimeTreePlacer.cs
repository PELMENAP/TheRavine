using UnityEngine;

public class RuntimeTreePlacer : MonoBehaviour, IPlaceable
{
    [SerializeField] private TreeMeshCollection _collection;
    [SerializeField] private MeshFilter _filter;

#if UNITY_EDITOR
    public TreeMeshCollection CaptureCollection => _collection;
#endif

    public Vector3 SizeAtBase(Vector3 rootScale, int seed, bool placed)
    {
        if (_filter == null || (!placed && _collection == null)) return default;
        Mesh mesh = placed ? _filter.sharedMesh : _collection.GetMesh(seed);
        if (mesh == null) return default;
        Matrix4x4 local = Matrix4x4.identity;
        for (Transform node = _filter.transform; node != transform; node = node.parent)
        {
            if (node == null) return default;
            local = Matrix4x4.TRS(Vector3.zero, node.localRotation, node.localScale) * local;
        }
        return ObjectGrowthMath.LocalSize(mesh.bounds.size, Matrix4x4.Scale(rootScale) * local);
    }

    public void Place(int seed)
    {
        _filter.sharedMesh = _collection.GetMesh(seed);
    }
}