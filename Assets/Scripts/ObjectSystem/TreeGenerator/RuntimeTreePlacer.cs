using UnityEngine;

public class RuntimeTreePlacer : MonoBehaviour, IPlaceable
{
    [SerializeField] private TreeMeshCollection _collection;
    [SerializeField] private MeshFilter _filter;

#if UNITY_EDITOR
    public TreeMeshCollection CaptureCollection => _collection;
#endif

    public void Place(int seed)
    {
        _filter.sharedMesh = _collection.GetMesh(seed);
    }
}