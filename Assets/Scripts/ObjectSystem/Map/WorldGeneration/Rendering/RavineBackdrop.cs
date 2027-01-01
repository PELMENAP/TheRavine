using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

using TheRavine.Extensions;
using TheRavine.Base;

namespace TheRavine.Generator.EndlessGenerators
{
    public sealed class RavineBackdrop : IEndless
    {
        public const string ShaderName = "The Ravine/Terrain/RavineBackdrop";

        // Parts along x that the camera culls on their own.
        private const int Parts = 10;
        private const float PlateauRowGrowth = 1.12f;

        private static readonly int WindowId = Shader.PropertyToID("_BackdropWindow");
        private readonly Bounds[] sourceBounds = new Bounds[Parts * 2];
        private static readonly int SideId = Shader.PropertyToID("_BackdropSide");
        private static readonly int HazeId = Shader.PropertyToID("_BackdropHaze");
        private static readonly int ExtentId = Shader.PropertyToID("_BackdropExtent");

        private readonly Mesh mesh;
        private readonly Material material;
        private readonly bool ownsMaterial;
        private readonly ExploredRelief explored;
        private readonly FarLand far;
        private readonly RenderParams[] draws = new RenderParams[Parts * 2];
        private readonly float cell;
        private readonly float partWidth;
        private readonly float reachX;
        private readonly float depth;
        private readonly float low;
        private readonly float high;

        private Matrix4x4 matrix = Matrix4x4.identity;
        private float originX = float.NaN;
        private float centerX;
        private bool hasCenter;

        public RavineBackdrop(MapGenerator generator, ChunkGenerationSettings settings, ExploredRelief explored, Material material, bool ownsMaterial)
        {
            this.material = material;
            this.ownsMaterial = ownsMaterial;
            this.explored = explored;

            RavineProfile ravine = generator.Ravine;
            cell = math.max(settings.backdropStep, 16f);
            int partColumns = (int)math.ceil(2f * math.max(settings.backdropReach, cell) / (cell * Parts));
            partWidth = partColumns * cell;
            reachX = partWidth * Parts * 0.5f;
            depth = DepthOf(settings);

            far = new FarLand(generator, reachX + cell, depth);
            mesh = BuildMesh(cell, partColumns, ravine.HalfWidth, math.rcp(ravine.InvRun), depth);

            float2 span = ravine.ElevationRange(0f, depth);
            low = -generator.ReliefHeight;
            high = span.y + generator.ReliefHeight;

            // Also global: the water reflects the wall with the same haze.
            float haze = math.max(settings.backdropHazeDensity, 0f);
            Shader.SetGlobalFloat(HazeId, haze);
            var extent = new Vector4(reachX, depth, generator.waterOffset.y, 0f);
            for (int i = 0; i < draws.Length; i++)
            {
                var block = new MaterialPropertyBlock();
                block.SetFloat(SideId, i < Parts ? 1f : -1f);
                block.SetFloat(HazeId, haze);
                block.SetVector(ExtentId, extent);
                draws[i] = new RenderParams(material)
                {
                    matProps = block,
                    shadowCastingMode = ShadowCastingMode.Off,
                    receiveShadows = false
                };
            }
        }

        private static float DepthOf(ChunkGenerationSettings settings) =>
            settings.ravineHalfWidth + settings.ravineRangeRun + math.max(settings.backdropPlateauReach, 0f);

        private static Mesh BuildMesh(float cell, int partColumns, float halfWidth, float wallRun, float end)
        {
            var rows = new List<float>(512) { 0f };
            for (float v = cell * 0.5f; v < halfWidth; v += cell) rows.Add(v);
            int wallRows = math.max((int)math.ceil(wallRun / cell), 1);
            for (int k = 0; k <= wallRows; k++) rows.Add(halfWidth + wallRun * k / wallRows);
            float step = cell;
            for (float v = halfWidth + wallRun + step; v < end; v += step)
            {
                rows.Add(v);
                step *= PlateauRowGrowth;
            }
            if (rows[rows.Count - 1] < end) rows.Add(end);

            int columns = partColumns * Parts + 1;
            int rowCount = rows.Count;
            float reachX = partColumns * Parts * cell * 0.5f;
            var vertices = new Vector3[columns * rowCount];
            for (int r = 0; r < rowCount; r++)
            for (int c = 0; c < columns; c++)
                vertices[r * columns + c] = new Vector3(-reachX + c * cell, 0f, rows[r]);

            var mesh = new Mesh { name = "RavineBackdrop" };
            mesh.indexFormat = vertices.Length > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(vertices);
            mesh.subMeshCount = Parts * 2;

            var indices = new int[partColumns * (rowCount - 1) * 6];
            for (int part = 0; part < Parts; part++)
            {
                int w = 0;
                for (int r = 0; r < rowCount - 1; r++)
                for (int c = part * partColumns; c < (part + 1) * partColumns; c++)
                {
                    int a = r * columns + c;
                    int b = a + 1;
                    int d = a + columns;
                    int e = d + 1;
                    indices[w++] = a; indices[w++] = d; indices[w++] = e;
                    indices[w++] = a; indices[w++] = e; indices[w++] = b;
                }
                mesh.SetIndices(indices, MeshTopology.Triangles, part, false);
                // The mirrored side needs the other winding.
                for (int i = 0; i < indices.Length; i += 3)
                    (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);
                mesh.SetIndices(indices, MeshTopology.Triangles, Parts + part, false);
            }
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(2f * reachX, 1e5f, 2f * end));
            mesh.UploadMeshData(true);
            return mesh;
        }

        public void UpdateChunk(long center)
        {
            hasCenter = true;
            centerX = (Position2Int.GetX(center) + 0.5f) * MapGenerator.chunkSize;
            Vector3 origin = MapGenerator.WindowOriginWorld(center);
            float half = MapGenerator.generationSize * 0.5f;
            // Keep a full terrain cell of overlap at the boundary with the streamed mesh.
            var window = new Vector4(origin.x + half, origin.z + half, half - MapGenerator.TerrainScale, 0f);
            for (int i = 0; i < draws.Length; i++) draws[i].matProps.SetVector(WindowId, window);
            explored.MoveTo(center);
            far.MoveTo(centerX);
        }

#if UNITY_EDITOR
        private int evaluatedFrame = -1, sections;
        private Camera evaluatedCamera;
        private Matrix4x4 projection, view;
        private RenderTexture destination;
        private float viewFov, viewAspect, viewFar;
        private Vector3 eyePosition;

        internal string Trace => $"frame {evaluatedFrame} · {evaluatedCamera?.name} · sections {sections}/{draws.Length} · " +
            $"eye {eyePosition:F2} · origin X {originX:F1} · FOV {viewFov:F2} · aspect {viewAspect:F3} · far {viewFar:F0} · " +
            (destination != null ? $"{destination.width}×{destination.height} {destination.depthStencilFormat}" : "screen");

        internal string WaitReason(Camera camera)
        {
            if (!far.Uploaded) return "backdrop height tiles pending";
            if (evaluatedFrame != Time.frameCount || camera != evaluatedCamera) return "backdrop camera/frame mismatch";
            if (destination != camera.targetTexture || projection != camera.nonJitteredProjectionMatrix ||
                view != camera.worldToCameraMatrix) return "backdrop target or projection changed";
            if ((camera.cullingMask & (1 << draws[0].layer)) == 0) return "camera excludes backdrop layer";
            // A completed frustum evaluation may reject all sections when looking away.
            return null;
        }
#endif

        public void Tick(long deadline)
        {
            if (!hasCenter) return;

            explored.Tick(Time.frameCount);
            far.Tick();

            Camera camera = Camera.main;
            float x = camera != null ? camera.transform.position.x : centerX;
            // Vertices keep their places in the world and lie on the texels of the explored land.
            float snapped = (math.floor(x / cell) + 0.5f) * cell;
            if (snapped != originX)
            {
                originX = snapped;
                matrix = Matrix4x4.Translate(new Vector3(snapped, 0f, 0f));
                for (int i = 0; i < draws.Length; i++)
                {
                    float side = i < Parts ? 1f : -1f;
                    float middle = snapped - reachX + (i % Parts + 0.5f) * partWidth;
                    sourceBounds[i] = new Bounds(new Vector3(middle, (low + high) * 0.5f, side * depth * 0.5f),
                        new Vector3(partWidth, high - low, depth));
                }
            }

            // The shader pulls distant vertices along their camera rays. Reject by the
            // side and near planes only, then enclose both original and pulled geometry.
            if (camera == null) return;
#if UNITY_EDITOR
            evaluatedFrame = Time.frameCount;
            evaluatedCamera = camera;
            projection = camera.nonJitteredProjectionMatrix;
            view = camera.worldToCameraMatrix;
            eyePosition = camera.transform.position;
            destination = camera.targetTexture;
            viewFov = camera.fieldOfView;
            viewAspect = camera.aspect;
            viewFar = camera.farClipPlane;
            sections = 0;
#endif
            Vector3 eye = camera.transform.position;
            Frustum6 frustum = Frustum6.FromViewProjection(camera.projectionMatrix * camera.worldToCameraMatrix);
            frustum.Far = new float4(0f, 0f, 0f, 1f);
            for (int i = 0; i < draws.Length; i++)
            {
                Bounds bounds = sourceBounds[i];
                if (!camera.orthographic && frustum.TestAabb(bounds.min, bounds.max) == FrustumTestResult.Outside) continue;
                bounds.Encapsulate(eye);
                draws[i].worldBounds = bounds;
                draws[i].camera = camera;
                Graphics.RenderMesh(in draws[i], mesh, i, matrix);
#if UNITY_EDITOR
                sections++;
#endif
            }
        }

        public void OnChunkDirty(long chunkKey) { }

        public void Dispose()
        {
            explored.Dispose();
            far.Dispose();
            if (mesh != null) Object.Destroy(mesh);
            if (ownsMaterial && material != null) Object.Destroy(material);
        }
    }
}
