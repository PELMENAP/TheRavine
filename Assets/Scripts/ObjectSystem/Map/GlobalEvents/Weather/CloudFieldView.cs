using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace TheRavine.Generator
{
    // Cloud meshes of the two lower layers and of the storm cells: one instance buffer, one draw per group of CloudField.
    public sealed class CloudFieldView : IDisposable
    {
        private const string MeshShader = "Weather/CloudMesh";
        private const float BoundsSize = 100000f;

        private static readonly int VerticesId      = Shader.PropertyToID("_CloudVertices");
        private static readonly int InstancesId     = Shader.PropertyToID("_CloudInstances");
        private static readonly int VertexStartId   = Shader.PropertyToID("_CloudVertexStart");
        private static readonly int VertexStrideId  = Shader.PropertyToID("_CloudVertexStride");
        private static readonly int InstanceStartId = Shader.PropertyToID("_CloudInstanceStart");
        private static readonly int ShiftId         = Shader.PropertyToID("_CloudShift");
        private static readonly int EyeId           = Shader.PropertyToID("_CloudEye");
        private static readonly int LowTopId        = Shader.PropertyToID("_CloudLowTop");

        private static readonly int[] ColorIds =
            { Shader.PropertyToID("_CloudColor"), Shader.PropertyToID("_StormColor"), Shader.PropertyToID("_FlashColor") };
        private static readonly int[] FloatIds =
        {
            Shader.PropertyToID("_StormDarken"), Shader.PropertyToID("_Sun"), Shader.PropertyToID("_Ambient"),
            Shader.PropertyToID("_Silver"), Shader.PropertyToID("_FlashGain")
        };

        private static readonly ProfilerMarker RebuildMarker = new("CloudField.Rebuild");

        private readonly CloudMeshes _meshes;
        private readonly CloudField _field;
        private readonly Material[] _materials = new Material[CloudField.GroupCount];
        private readonly MaterialPropertyBlock[] _props = new MaterialPropertyBlock[CloudField.GroupCount];
        private readonly MaterialPropertyBlock _bakeProps = new();
        private readonly GraphicsBuffer _vertices;
        private readonly GraphicsBuffer _indices;
        private readonly GraphicsBuffer _instances;
        private NativeArray<CloudStorm> _storms;
        private double2 _builtOffset;
        private float _builtSince;
        private int2 _key;
        private uint _rulesKey;
        private int _version;
        private bool _built;
        private bool _disposed;

        public int Count => _field.Count;
        public float Radius => _field.Radius;
        public float BaseRadius(int archetype) => _meshes.BaseRadius(archetype);

        public static CloudFieldView TryCreate(float radius, int maxStorms)
        {
            Shader shader = Resources.Load<Shader>(MeshShader);
            if (shader == null || !shader.isSupported)
            {
                RavineLog.Warning("[CloudFieldView] Cloud mesh shader not found, clouds are not rendered");
                return null;
            }
            return new CloudFieldView(shader, radius, maxStorms);
        }

        private CloudFieldView(Shader shader, float radius, int maxStorms)
        {
            _meshes = CloudMeshBuilder.Build();
            _field = new CloudField(radius, maxStorms, _meshes.Shapes);
            _storms = new NativeArray<CloudStorm>(math.max(maxStorms, 1), Allocator.Persistent);

            _vertices = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _meshes.Vertices.Length, Marshal.SizeOf<CloudVertex>());
            _vertices.SetData(_meshes.Vertices);
            _indices = new GraphicsBuffer(GraphicsBuffer.Target.Index, _meshes.Indices.Length, sizeof(uint));
            _indices.SetData(_meshes.Indices);
            _instances = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _field.Capacity, Marshal.SizeOf<CloudInstance>());

            for (int group = 0; group < CloudField.GroupCount; group++)
            {
                var material = new Material(shader) { hideFlags = HideFlags.DontSave };
                // Groups are ordered back to front: the last one keeps the queue of the shader.
                material.renderQueue = (int)RenderQueue.Transparent - 1 - CloudField.GroupCount + group;
                _materials[group] = material;
                _props[group] = new MaterialPropertyBlock();
                Bind(_props[group], CloudField.GroupLod(group));
            }
            // The bake draws the coarsest surfaces, whose indices start the index buffer.
            Bind(_bakeProps, CloudMeshBuilder.LodCount - 1);
            _bakeProps.SetInteger(InstanceStartId, 0);
        }

        private void Bind(MaterialPropertyBlock props, int lod)
        {
            props.SetBuffer(VerticesId, _vertices);
            props.SetBuffer(InstancesId, _instances);
            props.SetInteger(VertexStartId, _meshes.VertexStart[lod]);
            props.SetInteger(VertexStrideId, _meshes.VertexCount[lod]);
        }

        public void CopyLook(Material source)
        {
            if (source == null) return;
            foreach (Material target in _materials)
            {
                foreach (int id in ColorIds)
                    if (source.HasColor(id)) target.SetColor(id, source.GetColor(id));
                foreach (int id in FloatIds)
                    if (source.HasFloat(id)) target.SetFloat(id, source.GetFloat(id));
            }
        }

        // True when the instances were rebuilt. Between rebuilds only the uniforms move.
        public bool Update(WeatherEvent weather, float3 eye, in CloudMotion motion, float since)
        {
            WeatherRules rules = weather.Rules;
            double2 offset = motion.At(since);
            int2 key = CloudField.RebuildKey(eye.xz, offset);
            uint rulesKey = math.hash(new float4(rules.fairWeatherCover, rules.cloudClumping, rules.cloudSize, rules.cloudWisps));

            bool rebuild = !_built || weather.Version != _version || rulesKey != _rulesKey || math.any(key != _key);
            if (rebuild)
            {
                using (RebuildMarker.Auto())
                {
                    _built = true;
                    _version = weather.Version;
                    _rulesKey = rulesKey;
                    _key = key;
                    _builtOffset = offset;
                    _builtSince = since;
                    Rebuild(weather, eye, offset, motion.Velocity, since);
                }
            }

            float2 shift = (float2)(offset - _builtOffset);
            Shader.SetGlobalVector(ShiftId, new Vector4(shift.x, shift.y, since - _builtSince, 0f));
            Shader.SetGlobalVector(EyeId, new Vector4(eye.x, eye.y, eye.z, _field.Radius));
            Shader.SetGlobalFloat(LowTopId, rules.cloudPlaneY + 1f);
            return rebuild;
        }

        private void Rebuild(WeatherEvent weather, float3 eye, double2 offset, float2 velocity, float since)
        {
            WeatherRules rules = weather.Rules;
            int storms = math.min(weather.CellCount, _storms.Length);
            for (int i = 0; i < storms; i++)
            {
                float moisture = weather.CellMoisture(i);
                float charge = weather.CellCharge(i);
                _storms[i] = new CloudStorm
                {
                    Position = WeatherMath.Extrapolate(weather.CellPosition(i), velocity + weather.CellSteer(i), since),
                    Velocity = weather.CellSteer(i),
                    Radius = weather.CellRadius(i),
                    Envelope = weather.CellEnvelope(i),
                    Darkness = math.saturate(math.max(moisture * 0.7f, charge)),
                    Seed = StormSeed(weather, i)
                };
            }

            var input = new CloudFieldInput
            {
                Offset = offset,
                Eye = eye,
                Cover = rules.fairWeatherCover,
                Clumping = rules.cloudClumping,
                Size = rules.cloudSize,
                Wisps = rules.cloudWisps,
                LowY = rules.cloudPlaneY,
                MiddleY = rules.middleCloudPlaneY,
                LowThickness = rules.cloudThickness,
                MiddleThickness = rules.middleCloudThickness,
                CloudSpread = rules.cloudSpread,
                StormScale = rules.stormCloudScale,
                StormHeight = rules.stormCloudHeight,
                Bend = Bend(weather, velocity, since)
            };
            _field.Build(in input, _storms, storms);
            if (_field.Count > 0) _instances.SetData(_field.Instances, 0, 0, _field.Count);

            for (int group = 0; group < CloudField.GroupCount; group++)
                _props[group].SetInteger(InstanceStartId, _field.GroupStart(group));
        }

        private static CloudBend Bend(WeatherEvent weather, float2 velocity, float since)
        {
            AirField air = weather.Air;
            if (air == null) return default;
            return new CloudBend
            {
                Before = air.GridBefore,
                Now = air.Grid,
                Travel = weather.LastTravel,
                Drift = velocity * since,
                Distance = weather.Rules.cloudBend,
                Step = weather.LastStep,
                Since = since
            };
        }

        // A cell has no id: its constant traits seed its look for the whole life.
        public static uint StormSeed(WeatherEvent weather, int cell)
            => math.hash(new float3(weather.CellRadius(cell), weather.CellMoisture(cell), weather.CellCharge(cell)));

        public void Draw(Camera camera, float3 eye)
        {
            var bounds = new Bounds(eye, new Vector3(BoundsSize, BoundsSize, BoundsSize));
            for (int group = 0; group < CloudField.GroupCount; group++)
            {
                int count = _field.GroupSize(group);
                if (count == 0) continue;

                int lod = CloudField.GroupLod(group);
                var draw = new RenderParams(_materials[group])
                {
                    camera = camera,
                    matProps = _props[group],
                    shadowCastingMode = ShadowCastingMode.Off,
                    receiveShadows = false,
                    worldBounds = bounds
                };
                Graphics.RenderPrimitivesIndexed(in draw, MeshTopology.Triangles, _indices,
                    _meshes.IndexCount[lod], _meshes.IndexStart[lod], count);
            }
        }

        public void RecordBake(CommandBuffer commands, Material material)
        {
            if (_field.Count == 0) return;
            commands.DrawProcedural(_indices, Matrix4x4.identity, material, 0, MeshTopology.Triangles,
                _meshes.IndexCount[CloudMeshBuilder.LodCount - 1], _field.Count, _bakeProps);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            Shader.SetGlobalVector(ShiftId, Vector4.zero);
            Shader.SetGlobalVector(EyeId, Vector4.zero);
            foreach (Material material in _materials)
                if (material != null) UnityEngine.Object.Destroy(material);
            _vertices?.Release();
            _indices?.Release();
            _instances?.Release();
            if (_storms.IsCreated) _storms.Dispose();
            _field.Dispose();
            _meshes.Dispose();
        }
    }
}
