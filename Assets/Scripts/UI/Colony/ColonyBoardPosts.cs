using System;
using TMPro;
using Unity.Mathematics;
using UnityEngine;

using TheRavine.EntityControl;
using TheRavine.Generator;
using TheRavine.ViewControl;

// The boards themselves: two posts and a plank in the colour of the colony, one per place the server named.
public sealed class ColonyBoardPosts : IDisposable
{
    private const float Width = 2.4f;
    private const float Height = 2f;
    private const float LabelHeight = 2.8f;
    private const float LabelSize = 4f;

    private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
    private static readonly int MainColor = Shader.PropertyToID("_Color");

    private struct Post
    {
        public GameObject Root;
        public TextMeshPro Label;
        public Renderer[] Parts;
        public int ColonyId;
        public bool Near;
    }

    private readonly Post[] _posts = new Post[ColonyBoard.MaxPlaces];
    private readonly MaterialPropertyBlock _tint = new();
    private readonly string _key;
    private MapGenerator _map;

    public ColonyBoardPosts(string key) => _key = key;

    public void Apply(PlayerEntity player, float2 at)
    {
        if (_map == null) ServiceLocator.Services.TryGet(out _map);
        var places = player.BoardPlaces;
        int own = player.Body?.Colony?.ColonyId ?? 0;
        for (int i = 0; i < _posts.Length; i++)
        {
            ref Post post = ref _posts[i];
            if (i >= places.Length || _map == null || !_map.TrySampleHeightBilinear(places[i].Position.x, places[i].Position.y, out float ground))
            {
                if (post.Root != null) post.Root.SetActive(false);
                continue;
            }

            if (post.Root == null) Create(ref post);
            post.Root.SetActive(true);
            post.Root.transform.position = new Vector3(places[i].Position.x, ground, places[i].Position.y);

            bool near = math.distance(places[i].Position, at) <= player.BoardReach && (own == 0 || own == places[i].ColonyId);
            if (post.ColonyId == places[i].ColonyId && post.Near == near) continue;
            post.ColonyId = places[i].ColonyId;
            post.Near = near;
            post.Label.text = near ? ColonyPhenotype.Code(post.ColonyId) + "  [" + _key + "]" : ColonyPhenotype.Code(post.ColonyId);
            float3 rgb = ColonyPhenotype.Mineral(post.ColonyId);
            var color = new Color(rgb.x, rgb.y, rgb.z, 1f);
            _tint.SetColor(BaseColor, color);
            _tint.SetColor(MainColor, color);
            foreach (Renderer part in post.Parts) part.SetPropertyBlock(_tint);
        }
    }

    private static void Create(ref Post post)
    {
        post.Root = new GameObject("ColonyBoard");
        Transform root = post.Root.transform;
        post.Parts = new[]
        {
            Part(root, new Vector3(-Width * 0.4f, Height * 0.5f, 0f), new Vector3(0.15f, Height, 0.15f)),
            Part(root, new Vector3(Width * 0.4f, Height * 0.5f, 0f), new Vector3(0.15f, Height, 0.15f)),
            Part(root, new Vector3(0f, Height * 0.7f, -0.1f), new Vector3(Width, Height * 0.5f, 0.1f)),
        };

        var holder = new GameObject("Label");
        holder.transform.SetParent(root, false);
        holder.transform.localPosition = new Vector3(0f, LabelHeight, 0f);
        post.Label = holder.AddComponent<TextMeshPro>();
        post.Label.richText = false;
        post.Label.fontSize = LabelSize;
        post.Label.alignment = TextAlignmentOptions.Center;
        post.Label.textWrappingMode = TextWrappingModes.NoWrap;
        ViewOrientedTransform.Attach(holder, ViewOrientMode.Full);
        ViewOrientedTransform.Attach(post.Root, ViewOrientMode.Yaw);
    }

    // Nothing collides with a board: bodies and blocks pass it as they pass a nest.
    private static Renderer Part(Transform root, Vector3 at, Vector3 size)
    {
        GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
        UnityEngine.Object.Destroy(part.GetComponent<Collider>());
        part.transform.SetParent(root, false);
        part.transform.localPosition = at;
        part.transform.localScale = size;
        return part.GetComponent<Renderer>();
    }

    public void Dispose()
    {
        for (int i = 0; i < _posts.Length; i++)
            if (_posts[i].Root != null) UnityEngine.Object.Destroy(_posts[i].Root);
    }
}
