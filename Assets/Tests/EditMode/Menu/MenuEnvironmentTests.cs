using NUnit.Framework;
using TheRavine.Base;
using UnityEngine;
using UnityEngine.Rendering;

namespace TheRavine.Tests.EditMode
{
    [Category("Assets")]
    public sealed class MenuEnvironmentTests
    {
        [Test]
        public void CancelRestoresPooledAndInitiallyHiddenRenderers()
        {
            var a = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var b = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var item = a.GetComponent<Renderer>();
                var avatar = b.GetComponent<Renderer>();
                item.shadowCastingMode = ShadowCastingMode.TwoSided;
                avatar.forceRenderingOff = true;
                avatar.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                using var capture = new CaptureVisibility();
                capture.BeginRefresh();
                capture.Hide(item);
                capture.Hide(avatar);
                capture.EndRefresh();
                Assert.IsTrue(item.forceRenderingOff);
                Assert.AreEqual(ShadowCastingMode.Off, item.shadowCastingMode);
                avatar.forceRenderingOff = false;
                capture.BeginRefresh();
                capture.Hide(avatar);
                capture.EndRefresh();
                Assert.IsTrue(avatar.forceRenderingOff);
                Assert.IsFalse(item.forceRenderingOff);
                Assert.AreEqual(ShadowCastingMode.TwoSided, item.shadowCastingMode);
                capture.Dispose();
                Assert.IsTrue(avatar.forceRenderingOff);
                Assert.AreEqual(ShadowCastingMode.ShadowsOnly, avatar.shadowCastingMode);
                Assert.Zero(capture.Count);
            }
            finally
            {
                Object.DestroyImmediate(a);
                Object.DestroyImmediate(b);
            }
        }

        [Test]
        public void ReplacementWinsOverLegacyFlattenedTextureAtBothTiers()
        {
            var entry = new MenuSeasonPlateEntry
            {
                plateTexture = Texture2D.whiteTexture,
                lowCostFlattenedStill = Texture2D.blackTexture
            };
            Assert.AreSame(Texture2D.blackTexture, entry.ResolveTexture(true));
            entry.quality = "Original";
            Assert.AreSame(entry.plateTexture, entry.ResolveTexture(true));
            Assert.AreSame(entry.plateTexture, entry.ResolveTexture(false));
        }

        [TestCase(4f / 3f)]
        [TestCase(16f / 10f)]
        [TestCase(16f / 9f)]
        [TestCase(21f / 9f)]
        public void SummerPlate_HorizonUsesOneCropAndPreservesAspect(float aspect)
        {
            var data = ScriptableObject.CreateInstance<MenuBakedLandscapeData>();
            try
            {
                data.captureVerticalFov = 64.95432f;
                data.cameraRotation = Quaternion.Euler(-3.2967f, 65f, 0f);
                var entry = new MenuSeasonPlateEntry();
                float y = data.ScreenHorizon(entry, 50f, aspect);
                Assert.AreEqual(0.438236f, y, 0.0001f);
                entry.RecordView(data);
                data.cameraRotation = Quaternion.identity;
                data.captureVerticalFov = 30f;
                var crop = data.Crop(entry, 50f, aspect);
                Assert.IsTrue(crop.StaysWithinUnitBounds());
                Assert.AreEqual(aspect, crop.Scale.x * entry.aspect / crop.Scale.y, 0.0001f);
                float pitch = data.AlignedPitch(entry, 50f, aspect);
                Assert.AreEqual(y, MenuProjectionMath.ProjectedHorizonViewportY(Quaternion.Euler(pitch, 2f, 0f), 50f), 0.0001f);
            }
            finally { Object.DestroyImmediate(data); }
        }

        [Test]
        public void EmptySeason_PrefersSummerOverFirstValidSlot()
        {
            var data = ScriptableObject.CreateInstance<MenuBakedLandscapeData>();
            try
            {
                var spring = new MenuSeasonPlateEntry { season = MenuSeasonKind.Spring, plateTexture = Texture2D.whiteTexture };
                var summer = new MenuSeasonPlateEntry { season = MenuSeasonKind.Summer, plateTexture = Texture2D.blackTexture };
                data.seasonPlates = new[] { spring, null, new MenuSeasonPlateEntry { season = MenuSeasonKind.Winter }, summer };
                Assert.AreSame(summer, data.GetPlateEntry(MenuSeasonKind.Winter));
                Assert.AreSame(summer, data.GetPlateEntry(MenuSeasonKind.Autumn));
                Assert.AreSame(spring, data.GetPlateEntry(MenuSeasonKind.Spring));
            }
            finally { Object.DestroyImmediate(data); }
        }

        [Test]
        public void OverscanFov_ExpandsBaseFov()
        {
            float baseFov = 50f;
            float expanded = MenuProjectionMath.OverscannedVerticalFov(baseFov, 0.18f);
            Assert.Greater(expanded, baseFov);
            Assert.Less(expanded, 165f);
        }

        [Test]
        public void CropRect_CoversSupportedAspectsWithoutOutOfBounds()
        {
            float baseFov = 50f;
            float captureAspect = 16f / 9f;
            float captureFov = MenuProjectionMath.MinimumCaptureFovForWidestAspect(baseFov, 21f / 9f, captureAspect, 0.08f);

            foreach (float aspect in new[] { 4f / 3f, 16f / 10f, 16f / 9f, 21f / 9f })
            {
                MenuCropRect crop = MenuProjectionMath.ComputeCropRect(baseFov, aspect, captureFov, captureAspect);
                Assert.IsTrue(crop.StaysWithinUnitBounds(1e-3f), $"Crop exceeded unit UV bounds at aspect {aspect:F2}");
                // Non-stretching check: ratio of horizontal to vertical UV scale matches aspect ratio delta.
                float aspectRatio = aspect / captureAspect;
                Assert.AreEqual(aspectRatio, crop.Scale.x / crop.Scale.y, 1e-3f);
            }
        }

        [Test]
        public void SwayClamp_NeverExceedsCapturedOverscanBounds()
        {
            float baseFov = 50f;
            float captureAspect = 16f / 9f;
            float captureFov = MenuProjectionMath.OverscannedVerticalFov(baseFov, 0.22f);

            Vector2 clamped = MenuProjectionMath.ClampSway(new Vector2(25f, -15f), baseFov, captureAspect, captureFov, captureAspect, 0.01f);
            MenuCropRect crop = MenuProjectionMath.ComputeCropRect(baseFov, captureAspect, captureFov, captureAspect, clamped.x, clamped.y);
            Assert.IsTrue(crop.StaysWithinUnitBounds(0.02f));
        }

        [Test]
        public void MirroredPose_ReflectsAcrossWaterPlane()
        {
            var srcPos = new Vector3(1f, 3.5f, -5f);
            var srcRot = Quaternion.Euler(4f, 10f, 0f);
            const float waterY = 0.5f;

            MenuProjectionMath.ComputeMirroredPose(srcPos, srcRot, waterY, out Vector3 mPos, out Quaternion mRot);
            Assert.AreEqual(srcPos.x, mPos.x, 1e-4f);
            Assert.AreEqual(srcPos.z, mPos.z, 1e-4f);
            Assert.AreEqual(2f * waterY - srcPos.y, mPos.y, 1e-4f);
            Assert.AreEqual(-(srcRot * Vector3.forward).y, (mRot * Vector3.forward).y, 1e-3f);
        }

        [Test]
        public void StaleProjection_DetectsMovedCameraOrTooNarrowFov()
        {
            var pos = new Vector3(0f, 2f, -5f);
            var rot = Quaternion.Euler(2f, 0f, 0f);

            Assert.IsFalse(MenuProjectionMath.IsProjectionStale(60f, 16f / 9f, pos, rot, 50f, 16f / 9f, pos, rot));
            Assert.IsTrue(MenuProjectionMath.IsProjectionStale(60f, 16f / 9f, pos, rot, 50f, 16f / 9f, pos + Vector3.right * 1.5f, rot));
            Assert.IsTrue(MenuProjectionMath.IsProjectionStale(45f, 16f / 9f, pos, rot, 60f, 16f / 9f, pos, rot));
        }

        [Test]
        public void Catenary_PreservesExactEndpointsAndBrokenGroundTouch()
        {
            var start = new Vector3(0f, 6f, 0f);
            var end = new Vector3(10f, 5f, 0f);
            Assert.AreEqual(start, MenuCatenaryMath.Evaluate(start, end, 0.8f, 0f));
            Assert.AreEqual(end, MenuCatenaryMath.Evaluate(start, end, 0.8f, 1f));
            Vector3 mid = MenuCatenaryMath.Evaluate(start, end, 0.8f, 0.5f);
            Assert.AreEqual(4.7f, mid.y, 1e-4f);

            var groundEnd = new Vector3(3f, 0.4f, 1f);
            Assert.AreEqual(start, MenuCatenaryMath.EvaluateBroken(start, groundEnd, 0.4f, 0f));
            Assert.AreEqual(groundEnd, MenuCatenaryMath.EvaluateBroken(start, groundEnd, 0.4f, 1f));
        }

        [Test]
        public void SafeArea_ProtectsCenterTitleAndExitAcrossAspects()
        {
            foreach (float aspect in new[] { 4f / 3f, 16f / 9f, 21f / 9f })
            {
                Rect title = MenuSafeArea.TitleAndActionsViewport(aspect);
                Rect exit = MenuSafeArea.ExitButtonViewport(aspect);
                Assert.IsTrue(MenuSafeArea.OverlapsProtectedEntranceZone(title.center, aspect));
                Assert.IsTrue(MenuSafeArea.OverlapsProtectedEntranceZone(exit.center, aspect));
                Assert.IsFalse(MenuSafeArea.OverlapsProtectedEntranceZone(new Vector2(0.08f, 0.88f), aspect));
                Assert.Greater(exit.xMin, 0.7f);
                Assert.Greater(exit.yMin, 0.85f);
            }
        }

        [Test]
        public void SeasonResolver_PrioritizesSaveThenUiThenFallback()
        {
            Assert.AreEqual(MenuSeasonKind.Winter, MenuSeasonResolver.Resolve(MenuSeasonKind.Summer, false, true, MenuSeasonKind.Winter));
            Assert.AreEqual(MenuSeasonKind.Autumn, MenuSeasonResolver.Resolve(MenuSeasonKind.Autumn, false, false, MenuSeasonKind.Winter));
            Assert.AreEqual(MenuQualityTier.LowCost, MenuSeasonResolver.ResolveQualityTier(GraphicsPreset.Low, false));
            Assert.AreEqual(MenuQualityTier.LowCost, MenuSeasonResolver.ResolveQualityTier(GraphicsPreset.Ultra, true));
            Assert.AreEqual(MenuQualityTier.Ordinary, MenuSeasonResolver.ResolveQualityTier(GraphicsPreset.High, false));
        }
    }
}
