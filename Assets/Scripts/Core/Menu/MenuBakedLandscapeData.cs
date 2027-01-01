using System;
using UnityEngine;

namespace TheRavine.Base
{
    [Serializable]
    public sealed class MenuSeasonPlateEntry
    {
        public MenuSeasonKind season = MenuSeasonKind.Summer;
        public Texture2D plateTexture;
        public Texture2D silhouetteMask;
        public Texture2D waterReflectionTexture;
        public Texture2D lowCostFlattenedStill;
        public bool hasSeparateSky;
        [Tooltip("Optional feathered white water mask in uncropped plate UVs")]
        public Texture2D waterMask;
        public float captureFov;
        public float aspect;
        public Quaternion rotation;
        public MenuSeasonLighting lighting;

        public string capturedUtc;
        public string quality;
        public string sourcePath;
        public string imageHash;
        public string diagnostics;
        public float framingFov;

        public bool UsesFlattenedStill(bool lowCost) =>
            lowCost && string.IsNullOrEmpty(quality) && lowCostFlattenedStill != null;

        public Texture2D ResolveTexture(bool lowCost) =>
            UsesFlattenedStill(lowCost) ? lowCostFlattenedStill : plateTexture;

        public void RecordView(MenuBakedLandscapeData data)
        {
            capturedUtc = data.captureUtcIso;
            framingFov = data.baseVerticalFov;
            captureFov = data.captureVerticalFov;
            aspect = data.captureAspect;
            rotation = data.cameraRotation;
            lighting = data.lighting;
        }
    }

    [CreateAssetMenu(fileName = "MenuBakedLandscapeData", menuName = "TheRavine/Menu/Baked Landscape Data")]
    public sealed class MenuBakedLandscapeData : ScriptableObject
    {
        [Header("Schema")]
        public int schemaVersion = 1;
        public string captureUtcIso = "";
        public string sourceSceneName = "";
        public string sourceOriginNote = "";

        [Header("World Snapshot (Read-Only Metadata)")]
        public int worldSeed;
        public int windowChunkX;
        public int windowChunkZ;
        public Vector3 windowOriginWorld;
        public float waterHeight;
        public float projectedHorizonViewportY = 0.5f;

        [Header("Capture Camera & Projection")]
        public Vector3 cameraPosition;
        public Quaternion cameraRotation = Quaternion.identity;
        public float baseVerticalFov = 50f;
        public float captureVerticalFov = 60f;
        public float captureAspect = 16f / 9f;
        [Range(0f, 0.6f)] public float overscanFraction = 0.18f;
        public float nearClip = 0.3f;
        public float farClip = 1500f;
        public Matrix4x4 viewMatrix = Matrix4x4.identity;
        public Matrix4x4 projectionMatrix = Matrix4x4.identity;
        public Matrix4x4 viewProjectionMatrix = Matrix4x4.identity;
        public Rect centralSafeCropUv = new(0f, 0f, 1f, 1f);

        [Header("Capture Output Format")]
        public int masterWidth = 3840;
        public int masterHeight = 2160;
        public bool isLinearHdr;
        public bool skyBakedIntoPlate = true;
        public bool fogBakedIntoPlate = true;
        public bool tonemappingAppliedInPlate;

        [Header("Lighting Snapshot")]
        public MenuSeasonLighting lighting = MenuSeasonLighting.DefaultFor(MenuSeasonKind.Summer);

        [Header("Diagnostics")]
        public string[] rendererWarnings = Array.Empty<string>();
        public string compareNotes = "";

        [Header("Season Plates (Loaded One At A Time)")]
        public MenuSeasonPlateEntry[] seasonPlates = Array.Empty<MenuSeasonPlateEntry>();

        public MenuSeasonPlateEntry GetPlateEntry(MenuSeasonKind season)
        {
            if (seasonPlates == null) return null;
            MenuSeasonPlateEntry first = null, summer = null;
            foreach (var entry in seasonPlates)
            {
                if (entry == null || entry.plateTexture == null) continue;
                if (entry.season == season) return entry;
                if (entry.season == MenuSeasonKind.Summer) summer = entry;
                first ??= entry;
            }
            return summer ?? first;
        }

        public MenuCropRect Crop(MenuSeasonPlateEntry entry, float fov, float aspect)
        {
            return entry != null && entry.captureFov > 0f
                ? MenuProjectionMath.ComputeCropRect(fov, aspect, entry.captureFov, entry.aspect)
                : MenuProjectionMath.ComputeCropRect(fov, aspect, captureVerticalFov, captureAspect);
        }

        public float ScreenHorizon(MenuSeasonPlateEntry entry, float fov, float aspect)
        {
            var crop = Crop(entry, fov, aspect);
            float y = entry != null && entry.captureFov > 0f
                ? MenuProjectionMath.ProjectedHorizonViewportY(entry.rotation, entry.captureFov)
                : MenuProjectionMath.ProjectedHorizonViewportY(cameraRotation, captureVerticalFov);
            return (y - crop.Offset.y) / crop.Scale.y;
        }

        public float AlignedPitch(MenuSeasonPlateEntry entry, float fov, float aspect)
        {
            float ndc = 2f * ScreenHorizon(entry, fov, aspect) - 1f;
            return Mathf.Atan(ndc * Mathf.Tan(0.5f * fov * Mathf.Deg2Rad)) * Mathf.Rad2Deg;
        }

        public bool HasValidPlate(MenuSeasonKind season)
        {
            MenuSeasonPlateEntry entry = GetPlateEntry(season);
            return entry != null && entry.plateTexture != null;
        }

        public bool IsStaleFor(Camera camera, float positionTol = 0.05f, float rotationTol = 0.5f)
        {
            if (camera == null) return true;
            return MenuProjectionMath.IsProjectionStale(
                captureVerticalFov,
                captureAspect,
                cameraPosition,
                cameraRotation,
                camera.fieldOfView,
                camera.aspect,
                camera.transform.position,
                camera.transform.rotation,
                0.25f,
                positionTol,
                rotationTol);
        }
    }

    [Serializable]
    public sealed class MenuAssetProvenance
    {
        [Serializable]
        public sealed class Entry
        {
            public string assetPath;
            public string role;
            public int seed;
            public bool handAuthored;
            public string generatorVersion;
            public string sourceInput;
        }

        public string kitVersion = "1.0.0";
        public string generatedUtcIso = "";
        public Entry[] entries = Array.Empty<Entry>();
    }
}
