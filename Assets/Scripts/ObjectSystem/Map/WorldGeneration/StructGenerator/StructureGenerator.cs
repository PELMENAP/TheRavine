using Unity.Collections;
using UnityEngine;

namespace TheRavine.Generator
{
    // Editor preview of one structure preset: the collapsed grid drawn as gizmos, one colour per tile.
    // Structures in the world come from ChunkGenerationSettings.structurePresets; this component places nothing.
    public class StructureGenerator : MonoBehaviour
    {
        [SerializeField] private GenerationSettingsSO preset;
        [SerializeField] private Vector2Int startPoint;
        [SerializeField] private uint previewSeed = 1;

        private int[] preview;
        private Vector2Int previewSize;

        private void OnValidate() => preview = null;

        [ContextMenu("Reroll Preview")]
        private void Reroll()
        {
            previewSeed++;
            preview = null;
        }

        private void OnDrawGizmosSelected()
        {
            if (preset == null) return;
            preview ??= Collapse(preset, previewSeed, out previewSize);
            if (preview == null) return;

            float step = MapGenerator.TerrainScale;
            Vector3 origin = transform.position + new Vector3(startPoint.x, 0f, startPoint.y);
            for (int i = 0; i < preview.Length; i++)
            {
                int tile = preview[i];
                if (tile < 0) continue;

                Gizmos.color = Color.HSVToRGB(tile * 0.618034f % 1f, 0.65f, 0.95f);
                Vector3 centre = origin + new Vector3((i % previewSize.x + 0.5f) * step, 0.5f * step, (i / previewSize.x + 0.5f) * step);
                Gizmos.DrawCube(centre, Vector3.one * (step * 0.9f));
            }
        }

        private static int[] Collapse(GenerationSettingsSO source, uint seed, out Vector2Int size)
        {
            size = default;
            using StructureTable table = StructureTable.Bake(new[] { source }, Allocator.TempJob);
            if (table.Count == 0) return null;

            StructurePreset p = table.Presets[0];
            StructureCollapse collapse = StructureCollapse.Create(Allocator.TempJob);
            var rng = new FastRandom(seed);
            int cells = collapse.Run(p, table.Allow, table.Weights, table.Seeds, ref rng);

            var result = new int[cells];
            for (int i = 0; i < cells; i++) result[i] = collapse.Result[i];
            collapse.Dispose();

            size = new Vector2Int(p.Size.x, p.Size.y);
            return result;
        }
    }
}
