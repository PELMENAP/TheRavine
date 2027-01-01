using System;
using UnityEngine;

namespace TheRavine.Generator
{
    [CreateAssetMenu(menuName = "Ravine/Construction Appearance Catalog")]
    public sealed class ConstructionAppearanceCatalog : ScriptableObject
    {
        public const string ResourcePath = "Rendering/ConstructionAppearances";
        public const ushort Stone = 1;

        [Flags]
        public enum Forms : byte { None = 0, Unit = 1, Long = 2, Large = 4, All = Unit | Long | Large }

        [Serializable]
        public struct FaceStyle
        {
            [Min(0)] public int layer;
            [Range(0, 3)] public byte quarterTurns;

            public FaceStyle(int layer, byte quarterTurns = 0)
            {
                this.layer = layer;
                this.quarterTurns = quarterTurns;
            }

            public Vector2 Orient(Vector2 uv) => quarterTurns switch
            {
                1 => new Vector2(uv.y, 1f - uv.x),
                2 => Vector2.one - uv,
                3 => new Vector2(1f - uv.y, uv.x),
                _ => uv
            };
        }

        [Serializable]
        public struct Appearance
        {
            public ushort id;
            public Forms forms;
            public Color32 tint;
            public FaceStyle top, bottom, side;
            // West, east, south, north. Missing entries use side.
            public FaceStyle[] sides;

            public FaceStyle Face(int face)
            {
                if (face == 2) return bottom;
                if (face == 3) return top;
                int sideIndex = face < 2 ? face : face - 2;
                return sides != null && sideIndex < sides.Length ? sides[sideIndex] : side;
            }

            public bool IsValid(Forms form, int layers)
            {
                if (id == 0 || (forms & form) == 0 || tint.a != 255) return false;
                for (int i = 0; i < 6; i++)
                {
                    FaceStyle face = Face(i);
                    if ((uint)face.layer >= (uint)layers || face.quarterTurns > 3) return false;
                }
                return true;
            }
        }

        [SerializeField] private Texture2DArray textures;
        [SerializeField] private Appearance[] appearances = Array.Empty<Appearance>();

        private const int TextureSize = 32;
        private const int TextureLayers = 4;
        private static readonly Appearance[] BuiltIn =
        {
            new() { id = Stone, forms = Forms.All, tint = new Color32(157, 151, 145, 255), top = new FaceStyle(0), bottom = new FaceStyle(0), side = new FaceStyle(0) },
            new() { id = 2, forms = Forms.All, tint = new Color32(208, 112, 82, 255), top = new FaceStyle(1), bottom = new FaceStyle(2), side = new FaceStyle(3) },
            new() { id = 3, forms = Forms.All, tint = new Color32(91, 147, 187, 255), top = new FaceStyle(1), bottom = new FaceStyle(2), side = new FaceStyle(3) },
            new() { id = 4, forms = Forms.Unit | Forms.Long, tint = new Color32(199, 175, 117, 255), top = new FaceStyle(0), bottom = new FaceStyle(2), side = new FaceStyle(1, 1) }
        };

        private static bool loaded;
        private static ConstructionAppearanceCatalog active;

        public static ConstructionAppearanceCatalog Active
        {
            get
            {
                if (!loaded)
                {
                    active = Resources.Load<ConstructionAppearanceCatalog>(ResourcePath);
                    loaded = true;
                }
                return active;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() { loaded = false; active = null; }

        private bool HasTextures => textures != null && appearances != null && appearances.Length > 0;
        public Texture2DArray Textures => HasTextures ? textures : null;

        public static bool Allows(ObjectInfo type, ushort id)
            => id == 0 || (type != null && TryFind(type.ConstructionForm, id, out _));

        public static ushort ResolveId(ObjectInfo type, ushort id)
        {
            if (type == null) return 0;
            Forms form = type.ConstructionForm;
            if (TryFind(form, id, out _)) return id;
            if (TryFind(form, type.DefaultAppearanceId, out _)) return type.DefaultAppearanceId;
            return TryFind(form, Stone, out _) ? Stone : (ushort)0;
        }

        public static bool TryResolve(ObjectInfo type, ushort id, out Appearance appearance)
            => TryFind(type != null ? type.ConstructionForm : Forms.None, ResolveId(type, id), out appearance);

        public static bool TryFind(Forms form, ushort id, out Appearance appearance)
        {
            appearance = default;
            if (id == 0 || form == Forms.None) return false;
            var catalog = Active;
            return catalog != null && catalog.HasTextures
                ? Find(catalog.appearances, catalog.textures.depth, form, id, out appearance)
                : Find(BuiltIn, TextureLayers, form, id, out appearance);
        }

        public static ushort Next(ObjectInfo type, ushort current)
        {
            if (type == null) return 0;
            Forms form = type.ConstructionForm;
            var catalog = Active;
            bool custom = catalog != null && catalog.HasTextures;
            Appearance[] entries = custom ? catalog.appearances : BuiltIn;
            int layers = custom ? catalog.textures.depth : TextureLayers;
            ushort first = 0, next = 0;
            for (int i = 0; i < entries.Length; i++)
            {
                ushort id = entries[i].id;
                if (!Find(entries, layers, form, id, out _)) continue;
                if (first == 0 || id < first) first = id;
                if (id > current && (next == 0 || id < next)) next = id;
            }
            return next != 0 ? next : first;
        }

        internal static bool Find(Appearance[] entries, int layers, Forms form, ushort id, out Appearance appearance)
        {
            appearance = default;
            bool found = false;
            for (int i = 0; i < entries.Length; i++)
            {
                if (entries[i].id != id) continue;
                if (found || !entries[i].IsValid(form, layers)) return false;
                appearance = entries[i];
                found = true;
            }
            return found;
        }

#if UNITY_EDITOR
        public static Mesh CreateDefaultMesh(in Appearance appearance)
            => EndlessGenerators.ConstructionMeshBuilder.CreateCube(in appearance);
#endif

        public static Texture2DArray CreateBuiltInTextures(bool keepReadable = false)
        {
            var texture = new Texture2DArray(TextureSize, TextureSize, TextureLayers, TextureFormat.RGBA32, true, true)
            {
                name = "Construction patterns",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4
            };
            var pixels = new Color32[TextureSize * TextureSize];
            for (int layer = 0; layer < TextureLayers; layer++)
            {
                for (int y = 0; y < TextureSize; y++)
                for (int x = 0; x < TextureSize; x++)
                {
                    int grain = ((x * 19 ^ y * 31 ^ x * y) & 15) - 7;
                    bool joint = layer switch
                    {
                        1 => (x & 15) == 0 || (y & 15) == 0,
                        2 => (x + y & 7) == 0,
                        3 => (y & 7) == 0 || ((x + (y / 8 & 1) * 8) & 15) == 0,
                        _ => false
                    };
                    byte value = (byte)((joint ? 123 : 225) + grain);
                    pixels[x + y * TextureSize] = new Color32(value, value, value, 255);
                }
                texture.SetPixelData(pixels, 0, layer);
            }
            texture.Apply(true, !keepReadable);
            return texture;
        }
    }
}
