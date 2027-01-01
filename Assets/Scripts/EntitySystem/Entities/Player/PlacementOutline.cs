using System;
using UnityEngine;

using TheRavine.Extensions;
using TheRavine.Generator;

namespace TheRavine.EntityControl
{
    public sealed class PlacementOutline : IDisposable
    {
        private const int CellCount = ObjectInstInfo.MaxSecondary + 1;
        private const float Lift = 0.35f;

        private readonly GameObject root;
        private readonly LineRenderer[] lines = new LineRenderer[CellCount];
        private readonly Vector3[] corners = new Vector3[4];
        private readonly Material material;
        private long shownCell = AimSnap.NoCell;
        private ObjectInfo shownInfo;
        private float shownY;
        private PlacementPreviewState shownState;
        private Color freeColor;
        private Color blockedColor;
        private float width;

#if UNITY_EDITOR
        internal Transform VisualRoot => root != null ? root.transform : null;
#endif
        public bool IsValid => material != null;

        public PlacementOutline(Color free, Color blocked, float lineWidth)
        {
            freeColor = free;
            blockedColor = blocked;
            width = lineWidth;

            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null) return;

            material = new Material(shader);
            root = new GameObject("PlacementOutline");
            for (int i = 0; i < CellCount; i++)
            {
                var go = new GameObject("Cell");
                go.transform.SetParent(root.transform, false);
                LineRenderer line = go.AddComponent<LineRenderer>();
                line.sharedMaterial = material;
                line.loop = true;
                line.positionCount = 4;
                line.useWorldSpace = true;
                line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                line.receiveShadows = false;
                line.startWidth = line.endWidth = width;
                line.enabled = false;
                lines[i] = line;
            }
            root.SetActive(false);
        }

        public void Show(long cell, ObjectInfo info, float y, PlacementPreviewState state)
        {
            if (!IsValid || info == null || state == PlacementPreviewState.Hidden)
            {
                Hide();
                return;
            }

            if (cell == shownCell && ReferenceEquals(info, shownInfo) && y == shownY && state == shownState) return;

            bool grid = info.BuildGrid;
            float size = grid ? MapGenerator.BuildScale : MapGenerator.TerrainScale;
            Vector2Int origin = Footprint.Anchor(info, Position2Int.UnpackToVector(cell));
            Vector2Int[] offsets = info.AdditionalOccupiedCells;
            int count = offsets != null ? Math.Min(offsets.Length, ObjectInstInfo.MaxSecondary) : 0;

            Color color = state == PlacementPreviewState.Free ? freeColor : blockedColor;
            DrawCell(lines[0], origin, size, y, color);
            for (int i = 0; i < count; i++) DrawCell(lines[i + 1], origin + offsets[i] * (int)size, size, y, color);
            for (int i = count + 1; i < CellCount; i++) lines[i].enabled = false;

            root.SetActive(true);
            shownCell = cell;
            shownInfo = info;
            shownY = y;
            shownState = state;
        }

        public void Hide()
        {
            if (shownState == PlacementPreviewState.Hidden && shownCell == AimSnap.NoCell) return;
            shownCell = AimSnap.NoCell;
            shownInfo = null;
            shownState = PlacementPreviewState.Hidden;
            if (root != null) root.SetActive(false);
        }

        private void DrawCell(LineRenderer line, Vector2Int origin, float size, float y, Color color)
        {
            const float halfBuildStep = MapGenerator.BuildScale * 0.5f;
            float x0 = origin.x - halfBuildStep;
            float z0 = origin.y - halfBuildStep;
            float x1 = x0 + size;
            float z1 = z0 + size;
            float top = y + Lift;
            corners[0] = new Vector3(x0, top, z0);
            corners[1] = new Vector3(x1, top, z0);
            corners[2] = new Vector3(x1, top, z1);
            corners[3] = new Vector3(x0, top, z1);
            line.SetPositions(corners);
            line.startColor = line.endColor = color;
            line.enabled = true;
        }

        public void Dispose()
        {
            if (root != null) UnityEngine.Object.Destroy(root);
            if (material != null) UnityEngine.Object.Destroy(material);
        }
    }
}
