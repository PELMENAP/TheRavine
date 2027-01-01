using TheRavine.Generator;
using UnityEngine;

// Gives each fallen trunk, stump, sapling and piece of meat its own shape and turn from its place, and lays a long one along the slope.
public class RemainsPlacer : MonoBehaviour, IPlaceable
{
    [SerializeField] private Mesh[] variants;
    [SerializeField] private MeshFilter filter;
    [Tooltip("Half length and half width over which the view leans on the ground; 0 keeps that axis level.")]
    [SerializeField] private Vector2 reach;
    [Range(0f, 90f)]
    [SerializeField] private float maxTilt = 35f;

    public void Place(int seed)
    {
        int index = seed & int.MaxValue;
        filter.sharedMesh = variants[index % variants.Length];

        Quaternion turn = Quaternion.Euler(0f, index / variants.Length % 360, 0f);
        Quaternion tilt = Quaternion.identity;
        float lift = 0f;
        if ((reach.x > 0f || reach.y > 0f) && ServiceLocator.Services.TryGet(out MapGenerator map))
        {
            Vector3 along = Lean(map, turn * Vector3.right, reach.x, ref lift);
            Vector3 across = Lean(map, turn * Vector3.forward, reach.y, ref lift);
            tilt = Quaternion.RotateTowards(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, Vector3.Cross(across, along)), maxTilt);
        }

        Transform view = filter.transform;
        view.localRotation = tilt * turn;
        view.localPosition = new Vector3(0f, lift, 0f);
    }

    // Slope between the two ends; over a dip the body rests on its ends, over a hump on its middle.
    private Vector3 Lean(MapGenerator map, Vector3 direction, float half, ref float lift)
    {
        if (half <= 0f) return direction;

        Vector3 centre = transform.position;
        Vector3 end = direction * half;
        if (!map.TrySampleHeightBilinear(centre.x + end.x, centre.z + end.z, out float front)) front = centre.y;
        if (!map.TrySampleHeightBilinear(centre.x - end.x, centre.z - end.z, out float back)) back = centre.y;

        lift = Mathf.Max(lift, Mathf.Min((front + back) * 0.5f - centre.y, half * 0.5f));
        return direction + Vector3.up * ((front - back) / (2f * half));
    }
}
