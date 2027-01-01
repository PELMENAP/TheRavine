using System;
using UnityEngine;

namespace TheRavine.Base
{
    public readonly struct MenuCropRect
    {
        public readonly Vector2 Scale;
        public readonly Vector2 Offset;

        public MenuCropRect(Vector2 scale, Vector2 offset)
        {
            Scale = scale;
            Offset = offset;
        }

        public Vector2 TransformUv(Vector2 viewportUv) => new(
            viewportUv.x * Scale.x + Offset.x,
            viewportUv.y * Scale.y + Offset.y);

        public bool StaysWithinUnitBounds(float epsilon = 1e-4f) =>
            Offset.x >= -epsilon &&
            Offset.y >= -epsilon &&
            Offset.x + Scale.x <= 1f + epsilon &&
            Offset.y + Scale.y <= 1f + epsilon;
    }

    public static class MenuProjectionMath
    {
        public static readonly float[] SupportedAspects =
        {
            4f / 3f,
            16f / 10f,
            16f / 9f,
            21f / 9f,
            32f / 9f
        };

        /// <summary>
        /// Computes the vertical FOV needed to expand a reference perspective frustum by an overscan fraction.
        /// </summary>
        public static float OverscannedVerticalFov(float baseVerticalFovDeg, float overscanFraction)
        {
            float clampedFov = Mathf.Clamp(baseVerticalFovDeg, 5f, 140f);
            float overscan = Mathf.Clamp(overscanFraction, 0f, 0.6f);
            float halfRad = clampedFov * 0.5f * Mathf.Deg2Rad;
            float expandedHalfTan = Mathf.Tan(halfRad) * (1f + overscan);
            return Mathf.Clamp(2f * Mathf.Atan(expandedHalfTan) * Mathf.Rad2Deg, 5f, 165f);
        }

        /// <summary>
        /// Computes the crop-only UV transform (no stretching) that maps a screen viewport at targetAspect
        /// onto an overscanned perspective capture taken at captureVerticalFovDeg and captureAspect.
        /// </summary>
        public static MenuCropRect ComputeCropRect(
            float targetVerticalFovDeg,
            float targetAspect,
            float captureVerticalFovDeg,
            float captureAspect,
            float yawOffsetDeg = 0f,
            float pitchOffsetDeg = 0f)
        {
            float tFov = Mathf.Clamp(targetVerticalFovDeg, 1f, 170f);
            float cFov = Mathf.Clamp(captureVerticalFovDeg, 1f, 170f);
            float tAspect = Mathf.Max(targetAspect, 0.1f);
            float cAspect = Mathf.Max(captureAspect, 0.1f);

            float tanTargetY = Mathf.Tan(tFov * 0.5f * Mathf.Deg2Rad);
            float tanCaptureY = Mathf.Tan(cFov * 0.5f * Mathf.Deg2Rad);
            float tanTargetX = tanTargetY * tAspect;
            float tanCaptureX = tanCaptureY * cAspect;

            float scaleX = tanTargetX / Mathf.Max(tanCaptureX, 1e-5f);
            float scaleY = tanTargetY / Mathf.Max(tanCaptureY, 1e-5f);

            float shiftX = Mathf.Tan(yawOffsetDeg * Mathf.Deg2Rad) / Mathf.Max(tanCaptureX, 1e-5f) * 0.5f;
            float shiftY = Mathf.Tan(pitchOffsetDeg * Mathf.Deg2Rad) / Mathf.Max(tanCaptureY, 1e-5f) * 0.5f;

            float offsetX = 0.5f - scaleX * 0.5f + shiftX;
            float offsetY = 0.5f - scaleY * 0.5f + shiftY;
            return new MenuCropRect(new Vector2(scaleX, scaleY), new Vector2(offsetX, offsetY));
        }

        /// <summary>
        /// Computes the maximum safe yaw and pitch sway angles (degrees) allowed before the target camera
        /// frustum reaches the edge of the captured plate.
        /// </summary>
        public static Vector2 MaxSafeSwayDegrees(
            float targetVerticalFovDeg,
            float targetAspect,
            float captureVerticalFovDeg,
            float captureAspect,
            float safetyMarginUv = 0.01f)
        {
            float tFov = Mathf.Clamp(targetVerticalFovDeg, 1f, 170f);
            float cFov = Mathf.Clamp(captureVerticalFovDeg, 1f, 170f);
            float tAspect = Mathf.Max(targetAspect, 0.1f);
            float cAspect = Mathf.Max(captureAspect, 0.1f);

            float tanTargetY = Mathf.Tan(tFov * 0.5f * Mathf.Deg2Rad);
            float tanCaptureY = Mathf.Tan(cFov * 0.5f * Mathf.Deg2Rad);
            float tanTargetX = tanTargetY * tAspect;
            float tanCaptureX = tanCaptureY * cAspect;

            float marginX = Mathf.Clamp01(safetyMarginUv) * 2f * tanCaptureX;
            float marginY = Mathf.Clamp01(safetyMarginUv) * 2f * tanCaptureY;

            float availX = Mathf.Max(0f, tanCaptureX - tanTargetX - marginX);
            float availY = Mathf.Max(0f, tanCaptureY - tanTargetY - marginY);

            float maxYaw = Mathf.Atan(availX) * Mathf.Rad2Deg;
            float maxPitch = Mathf.Atan(availY) * Mathf.Rad2Deg;
            return new Vector2(maxYaw, maxPitch);
        }

        /// <summary>
        /// Clamps requested sway angles strictly within the captured plate's safe field.
        /// </summary>
        public static Vector2 ClampSway(
            Vector2 requestedYawPitchDeg,
            float targetVerticalFovDeg,
            float targetAspect,
            float captureVerticalFovDeg,
            float captureAspect,
            float safetyMarginUv = 0.01f)
        {
            Vector2 max = MaxSafeSwayDegrees(targetVerticalFovDeg, targetAspect, captureVerticalFovDeg, captureAspect, safetyMarginUv);
            return new Vector2(
                Mathf.Clamp(requestedYawPitchDeg.x, -max.x, max.x),
                Mathf.Clamp(requestedYawPitchDeg.y, -max.y, max.y));
        }

        /// <summary>
        /// Returns true when the capture FOV and aspect fully cover every aspect ratio in SupportedAspects without stretching.
        /// </summary>
        public static bool CoversAspect(
            float targetVerticalFovDeg,
            float targetAspect,
            float captureVerticalFovDeg,
            float captureAspect,
            float epsilon = 1e-4f)
        {
            MenuCropRect crop = ComputeCropRect(targetVerticalFovDeg, targetAspect, captureVerticalFovDeg, captureAspect);
            return crop.StaysWithinUnitBounds(epsilon);
        }

        /// <summary>
        /// Computes the minimum capture horizontal-to-vertical aspect needed to cover the widest target aspect
        /// at a given base FOV and overscan fraction.
        /// </summary>
        public static float MinimumCaptureFovForWidestAspect(
            float baseVerticalFovDeg,
            float widestTargetAspect,
            float captureAspect,
            float overscanFraction)
        {
            float baseTanX = Mathf.Tan(Mathf.Clamp(baseVerticalFovDeg, 1f, 170f) * 0.5f * Mathf.Deg2Rad) * Mathf.Max(widestTargetAspect, 0.1f);
            float requiredTanX = baseTanX * (1f + Mathf.Clamp(overscanFraction, 0f, 0.6f));
            float requiredTanY = requiredTanX / Mathf.Max(captureAspect, 0.1f);
            return Mathf.Clamp(2f * Mathf.Atan(requiredTanY) * Mathf.Rad2Deg, 5f, 165f);
        }

        /// <summary>
        /// Checks whether baked projection metadata matches a camera pose and framing within tolerances.
        /// </summary>
        public static bool IsProjectionStale(
            float bakedFov,
            float bakedAspect,
            Vector3 bakedPos,
            Quaternion bakedRot,
            float cameraFov,
            float cameraAspect,
            Vector3 cameraPos,
            Quaternion cameraRot,
            float fovToleranceDeg = 0.25f,
            float positionToleranceMeters = 0.05f,
            float rotationToleranceDeg = 0.5f)
        {
            if (bakedFov <= 0f || bakedAspect <= 0f) return true;
            if (!CoversAspect(cameraFov, cameraAspect, bakedFov, bakedAspect, 0.002f)) return true;
            if (bakedFov + fovToleranceDeg < cameraFov) return true;
            if ((cameraPos - bakedPos).sqrMagnitude > positionToleranceMeters * positionToleranceMeters) return true;
            if (Quaternion.Angle(cameraRot, bakedRot) > rotationToleranceDeg) return true;
            return false;
        }

        /// <summary>
        /// Projects a flat world-space horizon (Y = waterHeight) into normalized viewport Y (0 bottom, 1 top).
        /// </summary>
        public static float ProjectedHorizonViewportY(Quaternion cameraRotation, float verticalFovDeg)
        {
            Vector3 forward = cameraRotation * Vector3.forward;
            Vector3 up = cameraRotation * Vector3.up;
            Vector3 flatForward = new(forward.x, 0f, forward.z);
            if (flatForward.sqrMagnitude < 1e-6f) return 0.5f;
            flatForward.Normalize();
            float fwdDot = Vector3.Dot(flatForward, forward);
            if (fwdDot <= 1e-4f) return 0.5f;
            float upDot = Vector3.Dot(flatForward, up);
            float tanHalfY = Mathf.Tan(Mathf.Clamp(verticalFovDeg, 1f, 170f) * 0.5f * Mathf.Deg2Rad);
            float ndcY = (upDot / fwdDot) / Mathf.Max(tanHalfY, 1e-5f);
            return 0.5f + ndcY * 0.5f;
        }

        /// <summary>
        /// Computes a world-space mirrored camera pose across a horizontal water plane at y = waterHeight.
        /// </summary>
        public static void ComputeMirroredPose(
            Vector3 sourcePosition,
            Quaternion sourceRotation,
            float waterHeight,
            out Vector3 mirroredPosition,
            out Quaternion mirroredRotation)
        {
            mirroredPosition = new Vector3(sourcePosition.x, 2f * waterHeight - sourcePosition.y, sourcePosition.z);
            Vector3 forward = sourceRotation * Vector3.forward;
            Vector3 up = sourceRotation * Vector3.up;
            forward.y = -forward.y;
            up.y = -up.y;
            mirroredRotation = Quaternion.LookRotation(forward, up);
        }
    }
}
