using UnityEngine;

using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.Generator;
using TheRavine.ViewControl;

public sealed class CameraComponent : IComponent
{
    private Camera camera;
    private Transform cameraTransform;
    private readonly float MinDistance = 2f, SoftDistance = 4f;

    private readonly float SoftLerpSpeed = 2f;

    private readonly float FollowFactor = 4f;
    private float yaw, pitch, distance;
    private float opticsFovDelta, opticsDistanceDelta;
    private TransformComponent playerTransformComponent;
    private Vector3 pivot, targetPos, factMousePositionOffset;
    private MapGenerator map;

    public void SetUp(PlayerEntity playerEntity, Camera camera, Transform cameraTransform)
    {
        playerEntity.GetEntityComponent<EventBusComponent>().EventBus.Subscribe<AimAddition>(AimAdditionHandleEvent);
        playerEntity.GetEntityComponent<EventBusComponent>().EventBus.Subscribe<CameraPlace>(CameraPlaceHandleEvent);

        playerTransformComponent = playerEntity.GetEntityComponent<TransformComponent>();
        this.camera = camera;
        this.cameraTransform = cameraTransform;

        var rules = SimulationRules.CameraSettings;
        yaw = ViewOrientation.YawDegrees;
        pitch = rules.CameraPitchInitial;
        distance = DistanceFor(0f);

        pivot = AnchorOf(playerTransformComponent.GetEntityPosition());
        ApplyView();
    }

    private void AimAdditionHandleEvent(AEntity entity, AimAddition e)
    {
        factMousePositionOffset = new Vector3(e.Position.x, 0, e.Position.y);
    }

    private void CameraPlaceHandleEvent(AEntity entity, CameraPlace e)
    {
        var rules = SimulationRules.CameraSettings;
        yaw = e.yaw;
        pitch = Mathf.Clamp(e.pitch, rules.CameraPitchMin, rules.CameraPitchMax);
        distance = DistanceFor(e.scale);
        ApplyView();
    }

    private float DistanceFor(float scale) => SimulationRules.CameraSettings.Distance(scale, opticsDistanceDelta);

    // Viewer-only optics adjustment clamped strictly to SimulationRules.Camera bounds.
    public void SetOptics(float fovDelta, float maxDistanceDelta)
    {
        opticsFovDelta = fovDelta;
        opticsDistanceDelta = maxDistanceDelta;
        var rules = SimulationRules.CameraSettings;
        if (camera != null) camera.fieldOfView = rules.EffectiveFov(opticsFovDelta);
        distance = Mathf.Clamp(distance, rules.CameraDistanceMin, rules.EffectiveDistanceMax(opticsDistanceDelta));
        if (cameraTransform != null) ApplyView();
    }

#if UNITY_EDITOR
    public bool HoldCapturePose { get; set; }
#endif
    private void ApplyView()
    {
#if UNITY_EDITOR
        if (HoldCapturePose) return;
#endif
        Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 position = pivot + rotation * new Vector3(0f, 0f, -distance);

        if (map != null || ServiceLocator.Services.TryGet(out map))
        {
            if (map.TrySampleHeightBilinear(position.x, position.z, out float ground))
                position.y = Mathf.Max(position.y, ground + SimulationRules.CameraSettings.CameraTerrainClearance);
        }

        cameraTransform.SetPositionAndRotation(position, rotation);
        ViewOrientation.SetPivot(pivot);
        ViewOrientation.Set(yaw, pitch);
    }

    public void CameraUpdate()
    {
        UpdatePivot();
        ApplyView();
    }

    private static Vector3 AnchorOf(Vector3 playerPosition) =>
        playerPosition + new Vector3(0f, SimulationRules.CameraSettings.CameraPivotHeight, 0f);

    private void UpdatePivot()
    {
        targetPos = AnchorOf(playerTransformComponent.GetEntityPosition()) + factMousePositionOffset;

        var delta = targetPos - pivot;
        var dist = delta.magnitude;

        if (dist < MinDistance)
            return;

        if (dist < SoftDistance)
        {
            var t = Mathf.InverseLerp(MinDistance, SoftDistance, dist);
            var lerpSpeed = SoftLerpSpeed * t;

            pivot = Vector3.Lerp(pivot, targetPos, lerpSpeed * Time.deltaTime);
            return;
        }

        var speed = dist * FollowFactor;

        pivot = Vector3.MoveTowards(pivot, targetPos, speed * Time.deltaTime);
    }

    public void Dispose()
    {
        SetOptics(0f, 0f);
        ViewOrientation.ClearPivot();
    }

    public Camera GetCamera() => camera;

    private static Camera[] cameras = System.Array.Empty<Camera>();

    public static bool TryGetViewPoint(out Vector3 point, bool raycast = false)
    {
        if (ViewOrientation.HasPivot)
        {
            point = ViewOrientation.Pivot;
            return true;
        }

        return TryGetCameraPoint(ResolveViewCamera(), out point, raycast);
    }

    internal static bool UpdateLifeView(ref CameraFrustumState state, bool[] projected, out Vector3 center)
    {
        Camera camera = ResolveViewCamera();
        Camera previous = state.SourceCamera;
        float scale = 1f;
        if (camera != null && ServiceLocator.Services.TryGet(out GlobalSettingsController ctrl) && ctrl.Graphics != null)
            scale = ctrl.Graphics.Current;
        state.Update(camera, scale);
        if (!ReferenceEquals(previous, state.SourceCamera) && projected != null)
            System.Array.Clear(projected, 0, projected.Length);
        center = ViewOrientation.HasPivot ? ViewOrientation.Pivot : camera != null ? camera.transform.position : default;
        return ViewOrientation.HasPivot || camera != null;
    }

    private static bool IsViewCamera(Camera camera) =>
        camera != null && camera.isActiveAndEnabled && camera.cameraType == CameraType.Game &&
        camera.targetTexture == null && (camera.cullingMask & 1) != 0;

    private static Camera ResolveViewCamera()
    {
        Camera view = Camera.main;
        if (IsViewCamera(view)) return view;
        view = null;
        int count = Camera.allCamerasCount;
        if (cameras.Length < count) cameras = new Camera[count];
        count = Camera.GetAllCameras(cameras);
        for (int i = 0; i < count; i++)
        {
            Camera candidate = cameras[i];
            if (IsViewCamera(candidate) && (view == null || candidate.depth > view.depth)) view = candidate;
        }
        System.Array.Clear(cameras, 0, count);
        return view;
    }

    private static bool TryGetCameraPoint(Camera view, out Vector3 point, bool raycast)
    {
        point = default;
        if (view == null) return false;
        point = view.transform.position;
        if (raycast)
        {
            Ray ray = view.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            if (Physics.Raycast(ray, out RaycastHit hit, 2000f)) point = hit.point;
        }
        return true;
    }
}
