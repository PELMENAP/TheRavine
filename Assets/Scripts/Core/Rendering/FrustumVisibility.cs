using System.Runtime.CompilerServices;
using Unity.Mathematics;
using UnityEngine;

namespace TheRavine.Base
{
    public enum FrustumTestResult : byte
    {
        Outside = 0,
        Intersecting = 1,
        Inside = 2
    }

    // Six inward-facing normalized planes (nx, ny, nz, d): dot(n, p) + d >= 0 is inside.
    // Order matches GeometryUtility.CalculateFrustumPlanes: Left, Right, Bottom, Top, Near, Far.
    public struct Frustum6
    {
        public float4 Left;
        public float4 Right;
        public float4 Bottom;
        public float4 Top;
        public float4 Near;
        public float4 Far;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float4 NormalizePlane(float4 p)
        {
            float lenSq = math.lengthsq(p.xyz);
            if (!(lenSq > 1e-12f)) return float4.zero;
            return p * math.rsqrt(lenSq);
        }

        public static Frustum6 FromUnityPlanes(Plane[] planes)
        {
            if (planes == null || planes.Length < 6) return default;
            return new Frustum6
            {
                Left = NormalizePlane(new float4(planes[0].normal.x, planes[0].normal.y, planes[0].normal.z, planes[0].distance)),
                Right = NormalizePlane(new float4(planes[1].normal.x, planes[1].normal.y, planes[1].normal.z, planes[1].distance)),
                Bottom = NormalizePlane(new float4(planes[2].normal.x, planes[2].normal.y, planes[2].normal.z, planes[2].distance)),
                Top = NormalizePlane(new float4(planes[3].normal.x, planes[3].normal.y, planes[3].normal.z, planes[3].distance)),
                Near = NormalizePlane(new float4(planes[4].normal.x, planes[4].normal.y, planes[4].normal.z, planes[4].distance)),
                Far = NormalizePlane(new float4(planes[5].normal.x, planes[5].normal.y, planes[5].normal.z, planes[5].distance))
            };
        }

        // Expects standard OpenGL clip-space matrix (cam.projectionMatrix * cam.worldToCameraMatrix), where z is in [-w, w].
        public static Frustum6 FromViewProjection(Matrix4x4 vp)
        {
            float4 r0 = new(vp.m00, vp.m01, vp.m02, vp.m03);
            float4 r1 = new(vp.m10, vp.m11, vp.m12, vp.m13);
            float4 r2 = new(vp.m20, vp.m21, vp.m22, vp.m23);
            float4 r3 = new(vp.m30, vp.m31, vp.m32, vp.m33);

            return new Frustum6
            {
                Left = NormalizePlane(r3 + r0),
                Right = NormalizePlane(r3 - r0),
                Bottom = NormalizePlane(r3 + r1),
                Top = NormalizePlane(r3 - r1),
                Near = NormalizePlane(r3 + r2),
                Far = NormalizePlane(r3 - r2)
            };
        }

        public static Frustum6 FromPerspective(float3 position, float3 forward, float3 right, float3 up,
            float fovYDegrees, float aspect, float nearClip, float farClip)
        {
            float3 f = math.normalize(forward);
            float3 r = math.normalize(right);
            float3 u = math.normalize(up);
            float safeNear = math.max(nearClip, 1e-4f);
            float safeFar = math.max(farClip, safeNear + 1e-3f);
            float halfV = math.tan(math.radians(math.clamp(fovYDegrees, 1f, 178f) * 0.5f));
            float halfH = halfV * math.max(aspect, 1e-4f);

            float3 nearCenter = position + f * safeNear;
            float3 farCenter = position + f * safeFar;
            float3 leftN = math.normalize(f * halfH + r);
            float3 rightN = math.normalize(f * halfH - r);
            float3 bottomN = math.normalize(f * halfV + u);
            float3 topN = math.normalize(f * halfV - u);

            return new Frustum6
            {
                Left = PlaneFromPointNormal(position, leftN),
                Right = PlaneFromPointNormal(position, rightN),
                Bottom = PlaneFromPointNormal(position, bottomN),
                Top = PlaneFromPointNormal(position, topN),
                Near = PlaneFromPointNormal(nearCenter, f),
                Far = PlaneFromPointNormal(farCenter, -f)
            };
        }

        public static Frustum6 FromOrthographic(float3 position, float3 forward, float3 right, float3 up,
            float orthoSize, float aspect, float nearClip, float farClip)
        {
            float3 f = math.normalize(forward);
            float3 r = math.normalize(right);
            float3 u = math.normalize(up);
            float halfH = math.max(orthoSize, 1e-4f);
            float halfW = halfH * math.max(aspect, 1e-4f);
            float safeFar = math.max(farClip, nearClip + 1e-3f);

            return new Frustum6
            {
                Left = PlaneFromPointNormal(position - r * halfW, r),
                Right = PlaneFromPointNormal(position + r * halfW, -r),
                Bottom = PlaneFromPointNormal(position - u * halfH, u),
                Top = PlaneFromPointNormal(position + u * halfH, -u),
                Near = PlaneFromPointNormal(position + f * nearClip, f),
                Far = PlaneFromPointNormal(position + f * safeFar, -f)
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float4 PlaneFromPointNormal(float3 point, float3 normal)
        {
            float3 n = math.normalize(normal);
            return new float4(n, -math.dot(n, point));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public FrustumTestResult TestAabb(float3 min, float3 max, float margin = 0f)
        {
            float3 center = 0.5f * (min + max);
            float3 extents = 0.5f * (max - min) + math.max(margin, 0f);
            bool intersecting = false;

            if (!TestPlane(Left, center, extents, ref intersecting)) return FrustumTestResult.Outside;
            if (!TestPlane(Right, center, extents, ref intersecting)) return FrustumTestResult.Outside;
            if (!TestPlane(Bottom, center, extents, ref intersecting)) return FrustumTestResult.Outside;
            if (!TestPlane(Top, center, extents, ref intersecting)) return FrustumTestResult.Outside;
            if (!TestPlane(Near, center, extents, ref intersecting)) return FrustumTestResult.Outside;
            if (!TestPlane(Far, center, extents, ref intersecting)) return FrustumTestResult.Outside;

            return intersecting ? FrustumTestResult.Intersecting : FrustumTestResult.Inside;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public FrustumTestResult TestSphere(float3 center, float radius)
        {
            float r = math.max(radius, 0f);
            bool intersecting = false;

            if (!TestSpherePlane(Left, center, r, ref intersecting)) return FrustumTestResult.Outside;
            if (!TestSpherePlane(Right, center, r, ref intersecting)) return FrustumTestResult.Outside;
            if (!TestSpherePlane(Bottom, center, r, ref intersecting)) return FrustumTestResult.Outside;
            if (!TestSpherePlane(Top, center, r, ref intersecting)) return FrustumTestResult.Outside;
            if (!TestSpherePlane(Near, center, r, ref intersecting)) return FrustumTestResult.Outside;
            if (!TestSpherePlane(Far, center, r, ref intersecting)) return FrustumTestResult.Outside;

            return intersecting ? FrustumTestResult.Intersecting : FrustumTestResult.Inside;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool ContainsPoint(float3 point, float margin = 0f)
        {
            float m = -math.max(margin, 0f);
            return math.dot(Left.xyz, point) + Left.w >= m &&
                   math.dot(Right.xyz, point) + Right.w >= m &&
                   math.dot(Bottom.xyz, point) + Bottom.w >= m &&
                   math.dot(Top.xyz, point) + Top.w >= m &&
                   math.dot(Near.xyz, point) + Near.w >= m &&
                   math.dot(Far.xyz, point) + Far.w >= m;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Frustum6 ExpandMargin(in Frustum6 frustum, float margin)
        {
            float m = math.max(margin, 0f);
            return new Frustum6
            {
                Left = new float4(frustum.Left.xyz, frustum.Left.w + m),
                Right = new float4(frustum.Right.xyz, frustum.Right.w + m),
                Bottom = new float4(frustum.Bottom.xyz, frustum.Bottom.w + m),
                Top = new float4(frustum.Top.xyz, frustum.Top.w + m),
                Near = new float4(frustum.Near.xyz, frustum.Near.w + m),
                Far = new float4(frustum.Far.xyz, frustum.Far.w + m)
            };
        }

        public void WriteTo(Vector4[] dest6)
        {
            if (dest6 == null || dest6.Length < 6) return;
            dest6[0] = new Vector4(Left.x, Left.y, Left.z, Left.w);
            dest6[1] = new Vector4(Right.x, Right.y, Right.z, Right.w);
            dest6[2] = new Vector4(Bottom.x, Bottom.y, Bottom.z, Bottom.w);
            dest6[3] = new Vector4(Top.x, Top.y, Top.z, Top.w);
            dest6[4] = new Vector4(Near.x, Near.y, Near.z, Near.w);
            dest6[5] = new Vector4(Far.x, Far.y, Far.z, Far.w);
        }

        public bool SameAs(in Frustum6 other, float normalEps = 1e-4f, float distEps = 1e-2f) =>
            PlaneNear(Left, other.Left, normalEps, distEps) &&
            PlaneNear(Right, other.Right, normalEps, distEps) &&
            PlaneNear(Bottom, other.Bottom, normalEps, distEps) &&
            PlaneNear(Top, other.Top, normalEps, distEps) &&
            PlaneNear(Near, other.Near, normalEps, distEps) &&
            PlaneNear(Far, other.Far, normalEps, distEps);

        public void GetCorners(float3 position, float3 forward, float3 right, float3 up,
            bool ortho, float fovYDegrees, float orthoSize, float aspect, float nearClip, float farClip,
            Vector3[] out8)
        {
            if (out8 == null || out8.Length < 8) return;
            float nh, nw, fh, fw;
            if (ortho)
            {
                nh = fh = math.max(orthoSize, 1e-4f);
                nw = fw = nh * math.max(aspect, 1e-4f);
            }
            else
            {
                float tanHalf = math.tan(math.radians(math.clamp(fovYDegrees, 1f, 178f) * 0.5f));
                nh = nearClip * tanHalf;
                nw = nh * math.max(aspect, 1e-4f);
                fh = farClip * tanHalf;
                fw = fh * math.max(aspect, 1e-4f);
            }

            float3 nc = position + forward * nearClip;
            float3 fc = position + forward * farClip;
            out8[0] = nc - right * nw - up * nh;
            out8[1] = nc + right * nw - up * nh;
            out8[2] = nc + right * nw + up * nh;
            out8[3] = nc - right * nw + up * nh;
            out8[4] = fc - right * fw - up * fh;
            out8[5] = fc + right * fw - up * fh;
            out8[6] = fc + right * fw + up * fh;
            out8[7] = fc - right * fw + up * fh;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool PlaneNear(float4 a, float4 b, float nEps, float dEps) =>
            math.all(math.abs(a.xyz - b.xyz) <= nEps) && math.abs(a.w - b.w) <= dEps;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool TestPlane(float4 plane, float3 center, float3 extents, ref bool intersecting)
        {
            float dist = math.dot(plane.xyz, center) + plane.w;
            float radius = math.dot(math.abs(plane.xyz), extents);
            if (dist + radius < 0f) return false;
            if (dist - radius < 0f) intersecting = true;
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool TestSpherePlane(float4 plane, float3 center, float radius, ref bool intersecting)
        {
            float dist = math.dot(plane.xyz, center) + plane.w;
            if (dist + radius < 0f) return false;
            if (dist - radius < 0f) intersecting = true;
            return true;
        }
    }

    public struct HierarchicalBounds
    {
        public float3 Min;
        public float3 Max;

        public HierarchicalBounds(float3 min, float3 max)
        {
            Min = min;
            Max = max;
        }

        public static HierarchicalBounds Empty => new(
            new float3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity),
            new float3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity));

        public bool IsValid => math.all(Max >= Min) && math.all(math.isfinite(Min)) && math.all(math.isfinite(Max));
        public float3 Center => 0.5f * (Min + Max);
        public float3 Extents => 0.5f * (Max - Min);
        public float3 Size => Max - Min;
        public float Radius => math.length(Extents);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Encapsulate(float3 point)
        {
            Min = math.min(Min, point);
            Max = math.max(Max, point);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Encapsulate(float3 min, float3 max)
        {
            Min = math.min(Min, min);
            Max = math.max(Max, max);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Expand(float margin)
        {
            float m = math.max(margin, 0f);
            Min -= m;
            Max += m;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Bounds ToUnityBounds() => new(Center, math.max(Size, float3.zero));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static HierarchicalBounds FromUnityBounds(Bounds b) => new(b.min, b.max);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public FrustumTestResult TestWithParent(in Frustum6 frustum, FrustumTestResult parentResult, float margin = 0f)
        {
            if (parentResult == FrustumTestResult.Outside) return FrustumTestResult.Outside;
            if (parentResult == FrustumTestResult.Inside) return FrustumTestResult.Inside;
            return frustum.TestAabb(Min, Max, margin);
        }
    }

    public struct CameraFrustumState
    {
        // Main-thread views often sample the same matrix in succession.
        private static Matrix4x4 lastMatrix;
        private static Frustum6 lastPlanes;
        private static bool hasMatrix;

        public Frustum6 Frustum;
        public float3 Position;
        public float3 Forward;
        public float3 Right;
        public float3 Up;
        public bool IsOrthographic;
        public float FovDegrees;
        public float OrthoSize;
        public float Aspect;
        public float NearClip;
        public float FarClip;
        public int PixelWidth;
        public int PixelHeight;
        public float RenderScale;
        public Matrix4x4 ViewProjection;
        public int Revision;
        public bool Valid;
        public Camera SourceCamera { get; private set; }

        public float EffectivePixelHeight => math.max(1f, PixelHeight * math.clamp(RenderScale, 0.1f, 2f));

        public bool Update(Camera cam, float renderScale = 1f)
        {
            if (cam == null)
            {
                if (!Valid) return false;
                Valid = false;
                SourceCamera = null;
                Revision++;
                return true;
            }

            if (VisibilityRuntime.HasFrozenCamera && VisibilityRuntime.Effective.FreezeDebugCamera)
            {
                if (Valid && Revision == VisibilityRuntime.FrozenCamera.Revision) return false;
                this = VisibilityRuntime.FrozenCamera;
                return true;
            }

            Transform t = cam.transform;
            float3 pos = t.position;
            float3 fwd = t.forward;
            float3 right = t.right;
            float3 up = t.up;
            bool ortho = cam.orthographic;
            float fov = cam.fieldOfView;
            float orthoSize = cam.orthographicSize;
            float aspect = math.max(cam.aspect, 1e-4f);
            float near = cam.nearClipPlane;
            float far = math.max(cam.farClipPlane, near + 1e-3f);
            int pw = math.max(cam.pixelWidth, 1);
            int ph = math.max(cam.pixelHeight, 1);
            float dynScale = ScalableBufferManager.heightScaleFactor;
            float effScale = math.clamp(renderScale * (dynScale > 0.01f ? dynScale : 1f), 0.1f, 2f);
            Matrix4x4 vp = cam.projectionMatrix * cam.worldToCameraMatrix;
            bool changed = !Valid || !ViewProjection.Equals(vp) || !ReferenceEquals(SourceCamera, cam) ||
                math.lengthsq(pos - Position) > 1e-4f ||
                math.dot(fwd, Forward) < 0.999999f ||
                math.dot(up, Up) < 0.999999f ||
                ortho != IsOrthographic ||
                math.abs(fov - FovDegrees) > 1e-3f ||
                math.abs(orthoSize - OrthoSize) > 1e-3f ||
                math.abs(aspect - Aspect) > 1e-4f ||
                math.abs(near - NearClip) > 1e-4f ||
                math.abs(far - FarClip) > 1e-3f ||
                pw != PixelWidth ||
                ph != PixelHeight ||
                math.abs(effScale - RenderScale) > 1e-3f;

            if (!changed) return false;

            Position = pos;
            Forward = fwd;
            Right = right;
            Up = up;
            IsOrthographic = ortho;
            FovDegrees = fov;
            OrthoSize = orthoSize;
            Aspect = aspect;
            NearClip = near;
            FarClip = far;
            PixelWidth = pw;
            PixelHeight = ph;
            RenderScale = effScale;
            ViewProjection = vp;
            if (!hasMatrix || !lastMatrix.Equals(vp))
            {
                lastMatrix = vp;
                lastPlanes = Frustum6.FromViewProjection(vp);
                hasMatrix = true;
            }
            Frustum = lastPlanes;
            SourceCamera = cam;
            Valid = true;
            Revision++;
            return true;
        }
    }
}
