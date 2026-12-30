using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

using TheRavine.Base;
using TheRavine.Generator;

public sealed class BoidsMenuBackground : MonoBehaviour
{
    private static readonly int CursorOriginId = Shader.PropertyToID("cursorOrigin");
    private static readonly int CursorDirId = Shader.PropertyToID("cursorDir");
    private static readonly int CursorPrevOriginId = Shader.PropertyToID("cursorPrevOrigin");
    private static readonly int CursorPrevDirId = Shader.PropertyToID("cursorPrevDir");
    private static readonly int CursorParamsId = Shader.PropertyToID("cursorParams");
    private static readonly int ShockCenterId = Shader.PropertyToID("shockCenter");
    private static readonly int ShockParamsId = Shader.PropertyToID("shockParams");
    private static readonly int RenderBoidsId = Shader.PropertyToID("_Boids");
    private static readonly int CenterId = Shader.PropertyToID("_Center");
    private static readonly int RenderTimeId = Shader.PropertyToID("_Tm");
    private static readonly int ColorAId = Shader.PropertyToID("_ColorA");
    private static readonly int ColorBId = Shader.PropertyToID("_ColorB");
    private static readonly int FogColorId = Shader.PropertyToID("_FogColor");
    private static readonly int UiTitleRectId = Shader.PropertyToID("_UiTitleRect");
    private static readonly int UiExitRectId = Shader.PropertyToID("_UiExitRect");
    private static readonly int NearFadeId = Shader.PropertyToID("_NearFade");
    private static readonly int FarFadeId = Shader.PropertyToID("_FarFade");

    [SerializeField] private ComputeShader compute;
    [SerializeField] private Material material;
    [SerializeField] private Material fallbackMaterial;
    [SerializeField] private bool useWingedSilhouetteMesh = true;
    [SerializeField, Min(16)] private int count = 192;
    [SerializeField, Range(0.05f, 1f)] private float menuDensity = 0.65f;
    [SerializeField] private Vector3 extents = new(46f, 12f, 22f);
    [SerializeField, Min(0.5f)] private float perception = 4.5f;
    [SerializeField, Min(0.1f)] private float separationRadius = 2.1f;
    [SerializeField, Min(0.01f)] private float separationMin = 0.45f;
    [SerializeField, Range(4, 64)] private int maxNeighbors = 18;
    [SerializeField] private float separationWeight = 3.2f;
    [SerializeField] private float alignmentWeight = 1.6f;
    [SerializeField] private float cohesionWeight = 0.85f;
    [SerializeField] private float boundsWeight = 7f;
    [SerializeField] private float targetWeight = 1.4f;
    [SerializeField] private float noiseWeight = 0.9f;
    [SerializeField] private Vector2 speedRange = new(3.5f, 7.2f);
    [SerializeField] private float maxSteer = 11f;
    [SerializeField] private float maxDeltaTime = 0.033f;
    [SerializeField] private float targetSpeed = 0.11f;
    [SerializeField] private Vector3 targetRadius = new(32f, 5.5f, 10f);
    [SerializeField] private int seed = 1234;

    [Header("Distant Corridor & UI Clearance")]
    [SerializeField] private Vector2 nearFadeRange = new(24f, 40f);
    [SerializeField] private Vector2 farFadeRange = new(130f, 240f);
    [SerializeField, Range(0.1f, 1f)] private float lowCostCountScale = 0.35f;
    [SerializeField] private int cpuFallbackMaxCount = 28;
    [SerializeField] private float cpuBirdScale = 0.62f;

    [Header("Cursor")]
    [SerializeField] private bool enablePointerInteraction = true;
    [SerializeField] private float cursorRadius = 4.5f;
    [SerializeField] private float cursorSlope = 0.08f;
    [SerializeField] private float cursorStrength = 28f;
    [SerializeField] private float cursorTrail = 0.5f;
    [SerializeField] private float cursorMoveThreshold = 1f;
    [SerializeField] private float cursorIdleTime = 0.6f;
    [SerializeField] private float cursorFadeIn = 0.25f;
    [SerializeField] private float cursorFadeOut = 0.8f;
    [SerializeField] private TweenEase cursorEase = TweenEase.OutQuad;

    [Header("Shock Wave")]
    [SerializeField] private float shockMaxRadius = 36f;
    [SerializeField] private float shockWidth = 4f;
    [SerializeField] private float shockStrength = 42f;
    [SerializeField] private float shockDuration = 1.2f;
    [SerializeField] private TweenEase shockEase = TweenEase.OutCubic;

    [Header("Wind")]
    [SerializeField] private Vector2 windDirection = new(0.86f, 0.51f);
    [SerializeField] private float windStrength = 0.3f;
    [SerializeField] private float windDrift = 1.6f;

    private struct CpuBird
    {
        public Vector3 Position;
        public Vector3 Velocity;
        public float Phase;
        public float OrbitSpeed;
    }

    private static BoidsMenuBackground activeInstance;

    private BoidFlockGpu flock;
    private GraphicsBuffer argsBuffer;
    private MaterialPropertyBlock props;
    private Material runtimeFallbackMat;
    private Mesh mesh;
    private Camera cam;
    private WindField windField;
    private int frame;
    private float simTime;
    private float lastAspect = -1f;

    private bool useCpuFallback;
    private bool reducedMotion;
    private bool lowCost;
    private float seasonCountScale = 1f;
    private float seasonSpeedScale = 1f;
    private Color seasonNearColor = new(0.18f, 0.20f, 0.23f, 1f);
    private Color seasonFarColor = new(0.46f, 0.52f, 0.58f, 1f);
    private Color seasonFogColor = new(0.68f, 0.75f, 0.80f, 1f);
    private CpuBird[] cpuBirds;
    private Matrix4x4[] cpuMatrices;

    private Vector3 cursorOrigin, cursorDir, cursorPrevOrigin, cursorPrevDir;
    private Vector2 lastMouse;
    private float lastMoveTime;
    private float cursorFactor;
    private float cursorGoal;
    private TweenHandle cursorMotion;

    private Vector3 shockCenter;
    private float shockRadius;
    private TweenHandle shockMotion;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatic() => activeInstance = null;

    public void ApplySeasonPresentation(MenuSeasonPreset preset, bool isLowCost, bool isReducedMotion)
    {
        lowCost = isLowCost;
        reducedMotion = isReducedMotion;
        if (preset != null)
        {
            seasonCountScale = preset.birdCountScale;
            seasonSpeedScale = preset.birdSpeedScale;
            seasonNearColor = preset.birdColorNear;
            seasonFarColor = preset.birdColorFar;
            seasonFogColor = preset.lighting.fogColor;
            windDirection = preset.windDirection;
            windStrength = preset.windStrength;
        }
        ApplyVisualProperties();
    }

    private void OnEnable()
    {
        if (activeInstance != null && activeInstance != this)
        {
            Debug.LogWarning("[BoidsMenuBackground] Duplicate menu flock detected; disabling extra instance.");
            enabled = false;
            return;
        }
        activeInstance = this;

        cam = Camera.main;
        ServiceLocator.Services.TryGet(out windField);
        props = new MaterialPropertyBlock();

        mesh = useWingedSilhouetteMesh ? BuildMenuBirdMesh() : BoidFlockGpu.BuildMesh();
        useCpuFallback = !GraphicsDeviceAvailability.CanCompute || compute == null || material == null || lowCost;

        if (useCpuFallback)
        {
            InitCpuFallback();
        }
        else
        {
            InitGpuFlock();
        }

        simTime = 0f;
        frame = 0;
        cursorFactor = 0f;
        cursorGoal = 0f;
        shockRadius = 0f;
        lastAspect = -1f;
        lastMouse = Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
        UpdateCursorRay();
        cursorPrevOrigin = cursorOrigin;
        cursorPrevDir = cursorDir;
        ApplyVisualProperties();
    }

    private void InitGpuFlock()
    {
        int flockSize = Mathf.Max(24, Mathf.RoundToInt(count * menuDensity * seasonCountScale));
        flock = new BoidFlockGpu(compute, flockSize, extents, perception);
        argsBuffer = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, 1, GraphicsBuffer.IndirectDrawIndexedArgs.size);
        argsBuffer.SetData(new[]
        {
            new GraphicsBuffer.IndirectDrawIndexedArgs
            {
                indexCountPerInstance = mesh.GetIndexCount(0),
                instanceCount = (uint)flockSize
            }
        });

        SeedGpu(flockSize);

        BoidFlockGpu.ApplyWeights(compute, new BoidFlockWeights
        {
            separationRadius = separationRadius,
            separationMin = separationMin,
            maxNeighbors = maxNeighbors,
            separation = separationWeight,
            alignment = alignmentWeight,
            cohesion = cohesionWeight,
            bounds = boundsWeight,
            target = targetWeight,
            noise = noiseWeight,
            speedRange = speedRange * seasonSpeedScale,
            maxSteer = maxSteer
        });

        props.SetBuffer(RenderBoidsId, flock.Output);
    }

    private void InitCpuFallback()
    {
        if (fallbackMaterial == null)
        {
            Shader s = Shader.Find("The Ravine/Menu/BirdsFallback");
            if (s != null) runtimeFallbackMat = new Material(s) { hideFlags = HideFlags.DontSave };
        }

        int n = Mathf.Clamp(Mathf.RoundToInt(cpuFallbackMaxCount * seasonCountScale * (lowCost ? lowCostCountScale : 1f)), 6, cpuFallbackMaxCount);
        cpuBirds = new CpuBird[n];
        cpuMatrices = new Matrix4x4[n];

        var state = Random.state;
        Random.InitState(seed);
        for (int i = 0; i < n; i++)
        {
            Vector3 p = new(
                Random.Range(-extents.x * 0.85f, extents.x * 0.85f),
                Random.Range(-extents.y * 0.45f, extents.y * 0.55f),
                Random.Range(-extents.z * 0.5f, extents.z * 0.5f));
            float speed = Mathf.Lerp(speedRange.x, speedRange.y, Random.value) * seasonSpeedScale;
            cpuBirds[i] = new CpuBird
            {
                Position = p,
                Velocity = new Vector3(speed * (Random.value > 0.25f ? 1f : -1f), 0f, Random.Range(-0.8f, 0.8f)),
                Phase = Random.value * Mathf.PI * 2f,
                OrbitSpeed = Random.Range(0.18f, 0.36f)
            };
        }
        Random.state = state;
    }

    private void ApplyVisualProperties()
    {
        if (props == null) return;
        props.SetColor(ColorAId, seasonNearColor);
        props.SetColor(ColorBId, seasonFarColor);
        props.SetColor(FogColorId, seasonFogColor);
        props.SetVector(NearFadeId, new Vector4(nearFadeRange.x, nearFadeRange.y, 0f, 0f));
        props.SetVector(FarFadeId, new Vector4(farFadeRange.x, farFadeRange.y, 0f, 0f));
        UpdateUiSafeRects();
    }

    private void UpdateUiSafeRects()
    {
        cam = Camera.main;
        float aspect = cam != null ? cam.aspect : (16f / 9f);
        if (Mathf.Approximately(aspect, lastAspect)) return;
        lastAspect = aspect;
        props.SetVector(UiTitleRectId, MenuSafeArea.TitleFadeRectForShader(aspect));
        props.SetVector(UiExitRectId, MenuSafeArea.ExitFadeRectForShader(aspect));
    }

#if UNITY_EDITOR
    public bool HideForInspection { get; set; }
#endif

    private void Update()
    {
#if UNITY_EDITOR
        if (HideForInspection) return;
#endif
        if (reducedMotion) return;

        float dt = Mathf.Min(Time.unscaledDeltaTime, maxDeltaTime);
        simTime += dt;
        frame++;
        UpdateUiSafeRects();

        if (useCpuFallback)
        {
            UpdateCpuFallback(dt);
            return;
        }

        Vector3 target = new(
            Mathf.Sin(simTime * targetSpeed) * targetRadius.x,
            Mathf.Sin(simTime * targetSpeed * 1.4f + 1f) * targetRadius.y,
            Mathf.Cos(simTime * targetSpeed * 1.1f) * targetRadius.z);

        if (enablePointerInteraction) UpdateCursor();
        else SetCursorGoal(0f);

        BoidFlockGpu.ApplyFrame(compute, dt, simTime, frame, target, WindVelocity() * windDrift);
        compute.SetVector(CursorOriginId, cursorOrigin);
        compute.SetVector(CursorDirId, cursorDir);
        compute.SetVector(CursorPrevOriginId, cursorPrevOrigin);
        compute.SetVector(CursorPrevDirId, cursorPrevDir);
        compute.SetVector(CursorParamsId, new Vector4(cursorRadius, cursorSlope, cursorStrength * cursorFactor, cursorTrail));
        compute.SetVector(ShockCenterId, shockCenter);
        float shockFade = shockMotion.IsActive() ? 1f - shockRadius / Mathf.Max(shockMaxRadius, 1e-3f) : 0f;
        compute.SetVector(ShockParamsId, new Vector4(shockRadius, shockWidth, shockStrength * shockFade, 0f));

        flock.Dispatch();

        cursorPrevOrigin = cursorOrigin;
        cursorPrevDir = cursorDir;

        props.SetVector(CenterId, transform.position);
        props.SetFloat(RenderTimeId, simTime);

        RenderParams rp = new(material)
        {
            worldBounds = new Bounds(transform.position, extents * 2.5f),
            matProps = props,
            shadowCastingMode = ShadowCastingMode.Off,
            receiveShadows = false
        };
        Graphics.RenderMeshIndirect(rp, mesh, argsBuffer);
    }

    private void UpdateCpuFallback(float dt)
    {
        Material mat = fallbackMaterial != null ? fallbackMaterial : runtimeFallbackMat;
        if (mat == null || mesh == null || cpuBirds == null) return;

        Vector3 center = transform.position;
        Vector3 wind = WindVelocity() * 0.45f;
        for (int i = 0; i < cpuBirds.Length; i++)
        {
            ref CpuBird b = ref cpuBirds[i];
            float t = simTime * b.OrbitSpeed + b.Phase;
            Vector3 desired = new Vector3(Mathf.Sin(t) * extents.x * 0.8f, Mathf.Sin(t * 1.7f) * extents.y * 0.45f, Mathf.Cos(t * 0.9f) * extents.z * 0.6f) + wind;
            Vector3 steer = Vector3.ClampMagnitude((desired - b.Position) * 0.6f, maxSteer * 0.25f);
            b.Velocity = Vector3.ClampMagnitude(b.Velocity + steer * dt, speedRange.y * seasonSpeedScale);
            if (b.Velocity.sqrMagnitude < 1f) b.Velocity = Vector3.right * (speedRange.x * seasonSpeedScale);
            b.Position += b.Velocity * dt;

            float flap = 1f + 0.14f * Mathf.Sin(simTime * 6.5f + b.Phase);
            Quaternion rot = Quaternion.LookRotation(b.Velocity.normalized, Vector3.up);
            cpuMatrices[i] = Matrix4x4.TRS(center + b.Position, rot, new Vector3(cpuBirdScale, cpuBirdScale * flap, cpuBirdScale));
        }

        RenderParams rp = new(mat)
        {
            worldBounds = new Bounds(center, extents * 2.5f),
            matProps = props,
            shadowCastingMode = ShadowCastingMode.Off,
            receiveShadows = false
        };
        Graphics.RenderMeshInstanced(rp, mesh, 0, cpuMatrices, cpuBirds.Length);
    }

    private Vector3 WindVelocity()
    {
        if (windField != null)
        {
            WindParams w = windField.GetParams(simTime);
            float s = w.strength * (1f + w.pulseMagnitude * Mathf.Sin(simTime * w.pulse));
            return new Vector3(w.dir.x * s, 0f, w.dir.y * s);
        }
        Vector2 d = windDirection.sqrMagnitude > 1e-6f ? windDirection.normalized : Vector2.zero;
        return new Vector3(d.x, 0f, d.y) * windStrength;
    }

    private void UpdateCursorRay()
    {
        if (cam == null || Mouse.current == null) return;
        Ray ray = cam.ScreenPointToRay(Mouse.current.position.ReadValue());
        cursorOrigin = ray.origin - transform.position;
        cursorDir = ray.direction;
    }

    private void UpdateCursor()
    {
        Mouse mouse = Mouse.current;
        if (mouse == null || cam == null)
        {
            SetCursorGoal(0f);
            return;
        }

        Vector2 pos = mouse.position.ReadValue();
        bool inside = pos.x >= 0f && pos.y >= 0f && pos.x <= Screen.width && pos.y <= Screen.height;
        float now = Time.unscaledTime;

        if ((pos - lastMouse).sqrMagnitude > cursorMoveThreshold * cursorMoveThreshold)
        {
            lastMouse = pos;
            lastMoveTime = now;
        }

        UpdateCursorRay();

        bool active = inside && Application.isFocused && now - lastMoveTime < cursorIdleTime;
        SetCursorGoal(active ? 1f : 0f);

        if (inside && Application.isFocused && mouse.leftButton.wasPressedThisFrame) StartShock();
    }

    private void SetCursorGoal(float goal)
    {
        if (Mathf.Approximately(cursorGoal, goal)) return;
        cursorGoal = goal;
        cursorMotion.TryCancel();

        float duration = goal > cursorFactor ? cursorFadeIn : cursorFadeOut;
        cursorMotion = RavineTween.Create(cursorFactor, goal, Mathf.Max(duration * Mathf.Abs(goal - cursorFactor), 1e-3f))
            .WithEase(cursorEase)
            .IgnoreTimeScale()
            .Bind(this, static (v, self) => self.cursorFactor = v);
    }

    private void StartShock()
    {
        float t = Mathf.Max(Vector3.Dot(-cursorOrigin, cursorDir), 0f);
        shockCenter = cursorOrigin + cursorDir * t;
        shockMotion.TryCancel();
        shockRadius = 0f;
        shockMotion = RavineTween.Create(0f, shockMaxRadius, Mathf.Max(shockDuration, 1e-3f))
            .WithEase(shockEase)
            .IgnoreTimeScale()
            .Bind(this, static (v, self) => self.shockRadius = v);
    }

    private void OnDisable()
    {
        if (activeInstance == this) activeInstance = null;

        cursorMotion.TryCancel();
        shockMotion.TryCancel();
        cursorFactor = 0f;
        cursorGoal = 0f;
        shockRadius = 0f;

        flock?.Dispose();
        flock = null;
        argsBuffer?.Release();
        argsBuffer = null;
        if (mesh != null) Destroy(mesh);
        mesh = null;
        if (runtimeFallbackMat != null) Destroy(runtimeFallbackMat);
        runtimeFallbackMat = null;
    }

    private void SeedGpu(int flockSize)
    {
        var data = new BoidGpu[flockSize];
        var state = Random.state;
        Random.InitState(seed);

        for (int i = 0; i < flockSize; i++)
        {
            Vector3 p = Random.insideUnitSphere * 0.8f;
            data[i] = new BoidGpu
            {
                position = new Vector3(p.x * extents.x, p.y * extents.y, p.z * extents.z),
                phase = Random.value * Mathf.PI * 2f,
                velocity = Random.onUnitSphere * Mathf.Lerp(speedRange.x, speedRange.y, Random.value) * seasonSpeedScale,
                bank = 0f
            };
        }

        Random.state = state;
        flock.SetData(data);
    }

    /// <summary>
    /// Builds a lightweight readable winged bird silhouette (swept inner/outer wings, slim body, fanned tail).
    /// UV.x stores wing articulation weight (0 at spine, 1 at primary wingtips).
    /// </summary>
    public static Mesh BuildMenuBirdMesh()
    {
        var m = new Mesh { name = "MenuBirdSilhouette" };
        m.vertices = new[]
        {
            // Spine: beak (0), chest (1), tail root (2)
            new Vector3(0f, 0.01f, 0.42f),
            new Vector3(0f, 0.00f, 0.04f),
            new Vector3(0f, 0.02f, -0.34f),
            // Tail tips: left (3), right (4)
            new Vector3(-0.14f, 0.03f, -0.52f),
            new Vector3(0.14f, 0.03f, -0.52f),
            // Left wing: leading root (5), elbow lead (6), elbow trail (7), primary tip (8)
            new Vector3(-0.08f, 0.02f, 0.14f),
            new Vector3(-0.46f, 0.08f, 0.18f),
            new Vector3(-0.42f, 0.05f, -0.14f),
            new Vector3(-0.98f, -0.02f, -0.22f),
            // Right wing: leading root (9), elbow lead (10), elbow trail (11), primary tip (12)
            new Vector3(0.08f, 0.02f, 0.14f),
            new Vector3(0.46f, 0.08f, 0.18f),
            new Vector3(0.42f, 0.05f, -0.14f),
            new Vector3(0.98f, -0.02f, -0.22f)
        };
        m.uv = new[]
        {
            new Vector2(0f, 0f),
            new Vector2(0f, 0.5f),
            new Vector2(0f, 1f),
            new Vector2(0.12f, 1f),
            new Vector2(0.12f, 1f),
            new Vector2(0.08f, 0.2f),
            new Vector2(0.52f, 0.2f),
            new Vector2(0.48f, 0.8f),
            new Vector2(1f, 0.5f),
            new Vector2(0.08f, 0.2f),
            new Vector2(0.52f, 0.2f),
            new Vector2(0.48f, 0.8f),
            new Vector2(1f, 0.5f)
        };
        m.triangles = new[]
        {
            // Body & fanned tail
            0, 5, 1,  0, 1, 9,  1, 5, 2,  1, 2, 9,  2, 3, 4,
            // Left inner & outer wing
            5, 6, 1,  1, 6, 7,  6, 8, 7,
            // Right inner & outer wing
            9, 1, 10, 1, 11, 10, 10, 11, 12
        };
        m.RecalculateNormals();
        m.RecalculateBounds();
        m.UploadMeshData(true);
        return m;
    }
}
