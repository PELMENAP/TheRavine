using System;
using System.Runtime.InteropServices;
using Unity.Mathematics;
using UnityEngine;

namespace TheRavine.Generator
{
    public enum ParticleBillboardMode
    {
        CameraBillboard = 0,
        WindTiltedBillboard = 1
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ParticleGpuData
    {
        public float4 PosSize;
        public float4 Color;
        public float4 RotAgeSeed;
    }

    public struct SizeCurveLut
    {
        public float4 C0;
        public float4 C1;
        public float4 C2;
        public float4 C3;

        public static SizeCurveLut Constant(float value)
        {
            float4 v = new float4(value);
            return new SizeCurveLut { C0 = v, C1 = v, C2 = v, C3 = v };
        }

        public static SizeCurveLut FromCurve(AnimationCurve curve)
        {
            if (curve == null || curve.length == 0) return Constant(1f);
            SizeCurveLut lut = default;
            for (int i = 0; i < 16; i++)
                lut.Set(i, math.max(0f, curve.Evaluate(i / 15f)));
            return lut;
        }

        public float Evaluate(float t)
        {
            float x = math.saturate(t) * 15f;
            int i0 = (int)math.floor(x);
            int i1 = math.min(i0 + 1, 15);
            return math.lerp(Get(i0), Get(i1), x - i0);
        }

        private float Get(int index)
        {
            int vec = index >> 2;
            int lane = index & 3;
            return vec switch
            {
                0 => C0[lane],
                1 => C1[lane],
                2 => C2[lane],
                _ => C3[lane]
            };
        }

        private void Set(int index, float value)
        {
            int vec = index >> 2;
            int lane = index & 3;
            switch (vec)
            {
                case 0: C0[lane] = value; break;
                case 1: C1[lane] = value; break;
                case 2: C2[lane] = value; break;
                default: C3[lane] = value; break;
            }
        }
    }

    public struct ParticleSimParams
    {
        public float2 LifetimeRange;
        public float2 SizeRange;
        public float2 StartRotationRad;
        public float2 AngularVelocityRad;
        public float3 BaseForce;
        public float Drag;
        public float WindInfluence;
        public float FlutterStrength;
        public float FlutterFrequency;
        public float ViewDistanceSq;
        public int MaxSpawnPerEmitterStep;
        public float4 ColorMin;
        public float4 ColorMax;
        public SizeCurveLut SizeCurve;

        public static ParticleSimParams DefaultLeaves()
        {
            var curve = new AnimationCurve(
                new Keyframe(0f, 0.6583252f, 0f, 0f),
                new Keyframe(0.4376526f, 1f, 2f, 2f),
                new Keyframe(0.95944214f, 0.6312866f, 0f, 0f));

            float degToRad = math.PI / 180f;
            return new ParticleSimParams
            {
                LifetimeRange = new float2(10f, 10f),
                SizeRange = new float2(0.51f, 1f),
                StartRotationRad = new float2(0f, 180f * degToRad),
                AngularVelocityRad = new float2(45f * degToRad, 45f * degToRad),
                BaseForce = new float3(0f, -1.8f, 0f),
                Drag = 1.5f,
                WindInfluence = 1.5f,
                FlutterStrength = 0.45f,
                FlutterFrequency = 1.6f,
                ViewDistanceSq = 180f * 180f,
                MaxSpawnPerEmitterStep = 8,
                ColorMin = new float4(0.676f, 0.78f, 0.30f, 1f),
                ColorMax = new float4(0.52f, 0.90f, 0.32f, 1f),
                SizeCurve = SizeCurveLut.FromCurve(curve)
            };
        }
    }

    [CreateAssetMenu(fileName = "ParticlePreset", menuName = "TheRavine/Particles/Preset")]
    public sealed class ParticlePreset : ScriptableObject
    {
        [Header("Rendering")]
        public Material material;
        public Texture2D texture;
        public Color baseColor = new(0.67627156f, 0.6830191f, 0.33442098f, 1f);
        [Range(0f, 1f)] public float alphaCutoff = 0.247f;
        public ParticleBillboardMode billboardMode = ParticleBillboardMode.WindTiltedBillboard;
        [Range(0f, 1f)] public float seasonTintStrength = 0.65f;
        [Min(0f)] public float windTiltStrength = 0.18f;
        [Min(1f)] public float viewDistance = 180f;
        [Min(16)] public int poolCapacity = 4096;

        [Header("Emission")]
        [Min(0f)] public float defaultRate = 5f;
        [Min(1)] public int defaultMaxPerEmitter = 20;
        public Vector3 defaultBoxSize = new(10f, 20f, 10f);
        [Min(1)] public int maxSpawnPerEmitterStep = 8;

        [Header("Particle Lifecycle")]
        public Vector2 lifetimeRange = new(10f, 10f);
        public Vector2 sizeRange = new(0.51f, 1f);
        public AnimationCurve sizeOverLifetime = new(
            new Keyframe(0f, 0.6583252f, 0f, 0f),
            new Keyframe(0.4376526f, 1f, 2f, 2f),
            new Keyframe(0.95944214f, 0.6312866f, 0f, 0f));
        public Color colorMin = new(0.676f, 0.78f, 0.30f, 1f);
        public Color colorMax = new(0.52f, 0.90f, 0.32f, 1f);
        public Vector2 startRotationDeg = new(0f, 180f);
        public Vector2 angularVelocityDeg = new(45f, 45f);

        [Header("Motion & Wind")]
        public Vector3 baseForce = new(0f, -1.8f, 0f);
        [Min(0f)] public float drag = 1.5f;
        [Min(0f)] public float windInfluence = 1.5f;
        [Min(0f)] public float flutterStrength = 0.45f;
        [Min(0f)] public float flutterFrequency = 1.6f;

        public ParticleSimParams ToSimParams()
        {
            float degToRad = math.PI / 180f;
            float2 life = new float2(math.max(0.05f, lifetimeRange.x), math.max(0.05f, lifetimeRange.y));
            if (life.y < life.x) life.y = life.x;

            float2 size = new float2(math.max(0.001f, sizeRange.x), math.max(0.001f, sizeRange.y));
            if (size.y < size.x) size.y = size.x;

            float dist = math.max(0f, viewDistance);
            return new ParticleSimParams
            {
                LifetimeRange = life,
                SizeRange = size,
                StartRotationRad = new float2(startRotationDeg.x * degToRad, startRotationDeg.y * degToRad),
                AngularVelocityRad = new float2(angularVelocityDeg.x * degToRad, angularVelocityDeg.y * degToRad),
                BaseForce = baseForce,
                Drag = math.max(0f, drag),
                WindInfluence = math.max(0f, windInfluence),
                FlutterStrength = math.max(0f, flutterStrength),
                FlutterFrequency = math.max(0f, flutterFrequency),
                ViewDistanceSq = dist * dist,
                MaxSpawnPerEmitterStep = math.max(1, maxSpawnPerEmitterStep),
                ColorMin = new float4(colorMin.r, colorMin.g, colorMin.b, colorMin.a),
                ColorMax = new float4(colorMax.r, colorMax.g, colorMax.b, colorMax.a),
                SizeCurve = SizeCurveLut.FromCurve(sizeOverLifetime)
            };
        }

        [Serializable]
        public struct EmitterDefaults
        {
            public Vector3 boxSize;
            public float rate;
            public int maxParticles;
        }
    }
}
