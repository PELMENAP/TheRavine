using UnityEditor;
using UnityEngine;

namespace TheRavine.Editor
{
    // Keep the editable boxes in the source prefab. Only the imported copy uses the combined mesh.
    public sealed class ItemBoxPostprocessor : AssetPostprocessor
    {
        public override uint GetVersion() => 2;

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (AnyAffectsItems(imported, includeIcons: false) || AnyAffectsItems(deleted, includeIcons: true) ||
                AnyAffectsItems(moved, includeIcons: true) || AnyAffectsItems(movedFrom, includeIcons: true))
                ItemPipelineBuildCheck.ScheduleUpdate();
        }

        private static bool AnyAffectsItems(string[] paths, bool includeIcons)
        {
            foreach (string path in paths)
                if (path.StartsWith(ThingTool.MaterialFolder + "/") || path.StartsWith(ItemModelAssets.MeshFolder + "/") ||
                    includeIcons && path.StartsWith(ItemIconBaker.Folder + "/") ||
                    path.StartsWith("Assets/Scripts/ScriptableData/Item/") && path.EndsWith(".asset") ||
                    path.StartsWith("Assets/Prefabs/") && path.EndsWith(".prefab"))
                    return true;
            return false;
        }

        private void OnPostprocessPrefab(GameObject root)
        {
            if (root.name is not (BranchMenu.ItemId or CraftMenu.BarkId or CraftMenu.CharcoalId or CraftMenu.RationId
                or CraftMenu.ResinId or CraftMenu.TorchId or StoneToolsMenu.ThreadId or StoneToolsMenu.MaulId or WorldBalanceSetup.ThreadWadId)) return;
            if (assetPath != ThingTool.PrefabPath(root.name) || root.GetComponents<Component>().Length != 1) return;

            int count = root.transform.childCount;
            if (count < 2) return;
            var parts = new CombineInstance[count];
            MeshRenderer first = null;
            string partName = root.name == BranchMenu.ItemId ? "Stick" : "Box";
            for (int i = 0; i < count; i++)
            {
                Transform part = root.transform.GetChild(i);
                if (part.name != partName || !part.gameObject.activeSelf || part.childCount != 0 ||
                    part.GetComponents<Component>().Length != 3 || !part.TryGetComponent(out MeshFilter filter) ||
                    !part.TryGetComponent(out MeshRenderer renderer) || !renderer.enabled ||
                    renderer.sharedMaterials.Length != 1 || renderer.sharedMaterial == null || renderer.additionalVertexStreams != null) return;
                Mesh cube = filter.sharedMesh;
                if (cube == null || !cube.isReadable || cube.subMeshCount != 1 ||
                    !cube.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Color) ||
                    AssetDatabase.GetAssetPath(renderer.sharedMaterial) != ItemModelAssets.MaterialPath) return;
                if (i == 0) first = renderer;
                else if (renderer.sharedMaterial != first.sharedMaterial || renderer.gameObject.layer != first.gameObject.layer ||
                    renderer.shadowCastingMode != first.shadowCastingMode || renderer.receiveShadows != first.receiveShadows ||
                    renderer.renderingLayerMask != first.renderingLayerMask) return;

                parts[i] = new CombineInstance
                {
                    mesh = cube,
                    transform = Matrix4x4.TRS(part.localPosition, part.localRotation, part.localScale)
                };
            }

            var mesh = new Mesh { name = root.name };
            mesh.CombineMeshes(parts);
            context.AddObjectToAsset("CombinedBoxes", mesh);
            first.GetComponent<MeshFilter>().sharedMesh = mesh;
            first.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            first.transform.localScale = Vector3.one;
            for (int i = 1; i < count; i++) root.transform.GetChild(i).gameObject.SetActive(false);
        }
    }
}
