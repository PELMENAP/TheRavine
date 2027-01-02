using System;
using TheRavine.Base;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;

namespace TheRavine.Generator
{
    public struct EmitterOverrides
    {
        public byte OverrideLifetime;
        public byte OverrideMotion;
        public byte OverrideAppearance;
        public byte OverrideViewDistance;
        public float2 LifetimeRange;
        public float2 SizeRange;
        public float2 StartRotationRad;
        public float2 AngularVelocityRad;
        public float3 BaseForce;
        public float3 InitialVelocity;
        public float3 InitialVelocitySpread;
        public float Drag;
        public float WindInfluence;
        public float FlutterStrength;
        public float FlutterFrequency;
        public float ViewDistanceSq;
        public float4 ColorMin;
        public float4 ColorMax;
    }

    public sealed class ParticlePool : IDisposable
    {
        private static readonly ProfilerMarker StepMarker = new("Particles.Step");

        private const int DefaultEmitterCapacity = 64;

        private readonly int _capacity;
        private int _emitterCapacity;
        private bool _disposed;

        private NativeArray<float3> _pos;
        private NativeArray<float3> _vel;
        private NativeArray<float> _age;
        private NativeArray<float> _life;
        private NativeArray<float> _size0;
        private NativeArray<float> _rot;
        private NativeArray<float> _rotSpeed;
        private NativeArray<float> _seed;
        private NativeArray<float4> _color;
        private NativeArray<int> _particleEmitter;
        private NativeArray<int> _particleEmitterGen;
        private NativeArray<ParticleGpuData> _gpu;
        private NativeArray<int> _counters;
        private NativeArray<float3> _bounds;
        public float3 BoundsMin => _bounds[0];
        public float3 BoundsMax => _bounds[1];

        private NativeArray<float3> _emitterPos;
        private NativeArray<float3> _emitterHalfExtents;
        private NativeArray<float> _emitterRate;
        private NativeArray<int> _emitterMaxAlive;
        private NativeArray<int> _emitterAlive;
        private NativeArray<float> _emitterAccum;
        private NativeArray<uint> _emitterRng;
        private NativeArray<int> _emitterGen;
        private NativeArray<byte> _emitterActive;
        private NativeArray<EmitterOverrides> _emitterOverrides;

        private NativeArray<int> _activeHandles;
        private NativeArray<int> _handleToDense;
        private NativeArray<int> _freeHandles;
        private int _activeEmitterCount;
        private int _freeCount;
        private int _allocatedHandles;


        public ParticleSimParams Params;
        public int Capacity => _capacity;
        public int AliveCount => _counters.IsCreated ? _counters[0] : 0;
        public int VisibleCount => _counters.IsCreated ? _counters[1] : 0;
        public int EmitterCount => _activeEmitterCount;
        public NativeArray<ParticleGpuData> GpuData => _gpu;

        public ParticlePool(int capacity, in ParticleSimParams simParams, int initialEmitters = DefaultEmitterCapacity)
        {
            _capacity = math.max(16, capacity);
            _emitterCapacity = math.max(8, initialEmitters);
            Params = simParams;

            _pos = new NativeArray<float3>(_capacity, Allocator.Persistent);
            _vel = new NativeArray<float3>(_capacity, Allocator.Persistent);
            _age = new NativeArray<float>(_capacity, Allocator.Persistent);
            _life = new NativeArray<float>(_capacity, Allocator.Persistent);
            _size0 = new NativeArray<float>(_capacity, Allocator.Persistent);
            _rot = new NativeArray<float>(_capacity, Allocator.Persistent);
            _rotSpeed = new NativeArray<float>(_capacity, Allocator.Persistent);
            _seed = new NativeArray<float>(_capacity, Allocator.Persistent);
            _color = new NativeArray<float4>(_capacity, Allocator.Persistent);
            _particleEmitter = new NativeArray<int>(_capacity, Allocator.Persistent);
            _particleEmitterGen = new NativeArray<int>(_capacity, Allocator.Persistent);
            _gpu = new NativeArray<ParticleGpuData>(_capacity, Allocator.Persistent);
            _bounds = new NativeArray<float3>(2, Allocator.Persistent);
            _counters = new NativeArray<int>(2, Allocator.Persistent);

            AllocateEmitters(_emitterCapacity);
        }

        private void AllocateEmitters(int capacity)
        {
            _emitterPos = new NativeArray<float3>(capacity, Allocator.Persistent);
            _emitterHalfExtents = new NativeArray<float3>(capacity, Allocator.Persistent);
            _emitterRate = new NativeArray<float>(capacity, Allocator.Persistent);
            _emitterMaxAlive = new NativeArray<int>(capacity, Allocator.Persistent);
            _emitterAlive = new NativeArray<int>(capacity, Allocator.Persistent);
            _emitterAccum = new NativeArray<float>(capacity, Allocator.Persistent);
            _emitterRng = new NativeArray<uint>(capacity, Allocator.Persistent);
            _emitterGen = new NativeArray<int>(capacity, Allocator.Persistent);
            _emitterActive = new NativeArray<byte>(capacity, Allocator.Persistent);
            _emitterOverrides = new NativeArray<EmitterOverrides>(capacity, Allocator.Persistent);
            _activeHandles = new NativeArray<int>(capacity, Allocator.Persistent);
            _handleToDense = new NativeArray<int>(capacity, Allocator.Persistent);
            _freeHandles = new NativeArray<int>(capacity, Allocator.Persistent);
            for (int i = 0; i < capacity; i++) _handleToDense[i] = -1;
        }

        private void GrowEmitters()
        {
            int next = _emitterCapacity * 2;
            ResizeCopy(ref _emitterPos, next);
            ResizeCopy(ref _emitterHalfExtents, next);
            ResizeCopy(ref _emitterRate, next);
            ResizeCopy(ref _emitterMaxAlive, next);
            ResizeCopy(ref _emitterAlive, next);
            ResizeCopy(ref _emitterAccum, next);
            ResizeCopy(ref _emitterRng, next);
            ResizeCopy(ref _emitterGen, next);
            ResizeCopy(ref _emitterActive, next);
            ResizeCopy(ref _emitterOverrides, next);
            ResizeCopy(ref _activeHandles, next);
            ResizeCopyFill(ref _handleToDense, next, -1);
            ResizeCopy(ref _freeHandles, next);
            _emitterCapacity = next;
        }

        private static void ResizeCopy<T>(ref NativeArray<T> array, int nextCapacity) where T : struct
        {
            var grown = new NativeArray<T>(nextCapacity, Allocator.Persistent);
            NativeArray<T>.Copy(array, grown, array.Length);
            array.Dispose();
            array = grown;
        }

        private static void ResizeCopyFill(ref NativeArray<int> array, int nextCapacity, int fill)
        {
            var grown = new NativeArray<int>(nextCapacity, Allocator.Persistent);
            NativeArray<int>.Copy(array, grown, array.Length);
            for (int i = array.Length; i < nextCapacity; i++) grown[i] = fill;
            array.Dispose();
            array = grown;
        }

        public int RegisterEmitter(float3 position, float3 boxSize, float rate, int maxAlive, uint seed = 0u)
        {
            if (_disposed) return -1;

            int handle;
            if (_freeCount > 0)
            {
                handle = _freeHandles[--_freeCount];
            }
            else
            {
                if (_allocatedHandles >= _emitterCapacity) GrowEmitters();
                handle = _allocatedHandles++;
            }

            if (seed == 0u) seed = (uint)(handle + 1) * 0x9E3779B9u ^ 0x85EBCA6Bu;

            int dense = _activeEmitterCount++;
            _activeHandles[dense] = handle;
            _handleToDense[handle] = dense;

            _emitterPos[handle] = position;
            _emitterHalfExtents[handle] = math.max(boxSize, float3.zero) * 0.5f;
            _emitterRate[handle] = math.max(0f, rate);
            _emitterMaxAlive[handle] = math.max(0, maxAlive);
            _emitterAlive[handle] = 0;
            _emitterAccum[handle] = 0f;
            _emitterRng[handle] = seed;
            _emitterGen[handle] = _emitterGen[handle] + 1;
            _emitterActive[handle] = 1;
            _emitterOverrides[handle] = default;
            return handle;
        }

        public void UnregisterEmitter(int handle)
        {
            if (_disposed || (uint)handle >= (uint)_allocatedHandles || _emitterActive[handle] == 0) return;

            _emitterActive[handle] = 0;
            _emitterAlive[handle] = 0;
            _emitterOverrides[handle] = default;
            _emitterGen[handle] = _emitterGen[handle] + 1;

            int dense = _handleToDense[handle];
            int last = --_activeEmitterCount;
            if (dense != last)
            {
                int moved = _activeHandles[last];
                _activeHandles[dense] = moved;
                _handleToDense[moved] = dense;
            }
            _handleToDense[handle] = -1;
            _freeHandles[_freeCount++] = handle;
        }

        public void SetEmitterTransform(int handle, float3 position, float3 boxSize)
        {
            if (_disposed || (uint)handle >= (uint)_allocatedHandles || _emitterActive[handle] == 0) return;
            _emitterPos[handle] = position;
            _emitterHalfExtents[handle] = math.max(boxSize, float3.zero) * 0.5f;
        }

        public void SetEmitterEmission(int handle, float rate, int maxAlive)
        {
            if (_disposed || (uint)handle >= (uint)_allocatedHandles || _emitterActive[handle] == 0) return;
            _emitterRate[handle] = math.max(0f, rate);
            _emitterMaxAlive[handle] = math.max(0, maxAlive);
        }

        public void SetEmitterOverrides(int handle, in EmitterOverrides overrides)
        {
            if (_disposed || (uint)handle >= (uint)_allocatedHandles || _emitterActive[handle] == 0) return;
            _emitterOverrides[handle] = overrides;
        }

        public void Step(float dt, float time, float3 cameraPos, float2 extraWind, in WindSampler wind)
            => StepInternal(dt, time, cameraPos, extraWind, in wind, false, default, 0f);

        public void Step(float dt, float time, float3 cameraPos, float2 extraWind, in WindSampler wind,
            in Frustum6 frustum, float frustumMargin)
            => StepInternal(dt, time, cameraPos, extraWind, in wind, true, in frustum, math.max(frustumMargin, 0f));

        private void StepInternal(float dt, float time, float3 cameraPos, float2 extraWind, in WindSampler wind,
            bool useCulling, in Frustum6 frustum, float frustumMargin)
        {
            if (_disposed || dt < 0f) return;
            if (_activeEmitterCount == 0 && _counters[0] == 0)
            {
                _counters[1] = 0;
                return;
            }

            using (StepMarker.Auto())
            {
                var job = new ParticleStepJob
                {
                    Dt = dt,
                    Time = time,
                    CameraPos = cameraPos,
                    ExtraWind = extraWind,
                    Wind = wind,
                    Params = Params,
                    Capacity = _capacity,
                    ActiveEmitterCount = _activeEmitterCount,
                    UseCulling = (byte)(useCulling ? 1 : 0),
                    Frustum = frustum,
                    FrustumMargin = frustumMargin,
                    Pos = _pos,
                    Vel = _vel,
                    Age = _age,
                    Life = _life,
                    Size0 = _size0,
                    Rot = _rot,
                    RotSpeed = _rotSpeed,
                    Seed = _seed,
                    Color = _color,
                    ParticleEmitter = _particleEmitter,
                    ParticleEmitterGen = _particleEmitterGen,
                    Gpu = _gpu,
                    Counters = _counters,
                    Bounds = _bounds,
                    EmitterPos = _emitterPos,
                    EmitterHalfExtents = _emitterHalfExtents,
                    EmitterRate = _emitterRate,
                    EmitterMaxAlive = _emitterMaxAlive,
                    EmitterAlive = _emitterAlive,
                    EmitterAccum = _emitterAccum,
                    EmitterRng = _emitterRng,
                    EmitterGen = _emitterGen,
                    EmitterOverrides = _emitterOverrides,
                    ActiveHandles = _activeHandles
                };
                job.Run();
            }
        }

        public void StepNaiveReference(float dt, float time, float3 cameraPos, float2 extraWind, in WindSampler wind)
        {
            if (_disposed || dt < 0f) return;
            Frustum6 empty = default;
            ParticleStepMath.Execute(
                dt, time, cameraPos, extraWind, in wind, in Params, _capacity, _activeEmitterCount,
                false, in empty, 0f,
                _pos, _vel, _age, _life, _size0, _rot, _rotSpeed, _seed, _color,
                _particleEmitter, _particleEmitterGen, _gpu, _counters, _bounds,
                _emitterPos, _emitterHalfExtents, _emitterRate, _emitterMaxAlive, _emitterAlive,
                _emitterAccum, _emitterRng, _emitterGen, _emitterOverrides, _activeHandles);
        }

        public void StepNaiveReference(float dt, float time, float3 cameraPos, float2 extraWind, in WindSampler wind,
            in Frustum6 frustum, float frustumMargin)
        {
            if (_disposed || dt < 0f) return;
            ParticleStepMath.Execute(
                dt, time, cameraPos, extraWind, in wind, in Params, _capacity, _activeEmitterCount,
                true, in frustum, math.max(frustumMargin, 0f),
                _pos, _vel, _age, _life, _size0, _rot, _rotSpeed, _seed, _color,
                _particleEmitter, _particleEmitterGen, _gpu, _counters, _bounds,
                _emitterPos, _emitterHalfExtents, _emitterRate, _emitterMaxAlive, _emitterAlive,
                _emitterAccum, _emitterRng, _emitterGen, _emitterOverrides, _activeHandles);
        }

        public void Clear()
        {
            if (_disposed) return;
            _counters[0] = 0;
            _counters[1] = 0;
            for (int i = 0; i < _activeEmitterCount; i++)
            {
                int h = _activeHandles[i];
                _emitterAlive[h] = 0;
                _emitterAccum[h] = 0f;
            }
        }

        public float3 GetPosition(int index) => _pos[index];
        public float3 GetVelocity(int index) => _vel[index];
        public float GetAge(int index) => _age[index];
        public float GetEmitterAlive(int handle) => (uint)handle < (uint)_allocatedHandles ? _emitterAlive[handle] : 0;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (_pos.IsCreated) _pos.Dispose();
            if (_vel.IsCreated) _vel.Dispose();
            if (_age.IsCreated) _age.Dispose();
            if (_life.IsCreated) _life.Dispose();
            if (_size0.IsCreated) _size0.Dispose();
            if (_rot.IsCreated) _rot.Dispose();
            if (_rotSpeed.IsCreated) _rotSpeed.Dispose();
            if (_seed.IsCreated) _seed.Dispose();
            if (_color.IsCreated) _color.Dispose();
            if (_particleEmitter.IsCreated) _particleEmitter.Dispose();
            if (_particleEmitterGen.IsCreated) _particleEmitterGen.Dispose();
            if (_gpu.IsCreated) _gpu.Dispose();
            if (_bounds.IsCreated) _bounds.Dispose();
            if (_counters.IsCreated) _counters.Dispose();

            if (_emitterPos.IsCreated) _emitterPos.Dispose();
            if (_emitterHalfExtents.IsCreated) _emitterHalfExtents.Dispose();
            if (_emitterRate.IsCreated) _emitterRate.Dispose();
            if (_emitterMaxAlive.IsCreated) _emitterMaxAlive.Dispose();
            if (_emitterAlive.IsCreated) _emitterAlive.Dispose();
            if (_emitterAccum.IsCreated) _emitterAccum.Dispose();
            if (_emitterRng.IsCreated) _emitterRng.Dispose();
            if (_emitterGen.IsCreated) _emitterGen.Dispose();
            if (_emitterActive.IsCreated) _emitterActive.Dispose();
            if (_emitterOverrides.IsCreated) _emitterOverrides.Dispose();
            if (_activeHandles.IsCreated) _activeHandles.Dispose();
            if (_handleToDense.IsCreated) _handleToDense.Dispose();
            if (_freeHandles.IsCreated) _freeHandles.Dispose();
        }
    }

    internal static class ParticleStepMath
    {
        private const float TwoPi = math.PI * 2f;

        private static uint NextHash(ref uint state)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return state == 0u ? 1u : state;
        }

        private static float Next01(ref uint state)
            => (NextHash(ref state) & 0xFFFFFFu) * (1f / 16777216f);

        public static void Execute(
            float dt,
            float time,
            float3 cameraPos,
            float2 extraWind,
            in WindSampler wind,
            in ParticleSimParams p,
            int capacity,
            int activeEmitterCount,
            bool useCulling,
            in Frustum6 frustum,
            float frustumMargin,
            NativeArray<float3> pos,
            NativeArray<float3> vel,
            NativeArray<float> age,
            NativeArray<float> life,
            NativeArray<float> size0,
            NativeArray<float> rot,
            NativeArray<float> rotSpeed,
            NativeArray<float> seed,
            NativeArray<float4> color,
            NativeArray<int> particleEmitter,
            NativeArray<int> particleEmitterGen,
            NativeArray<ParticleGpuData> gpu,
            NativeArray<int> counters, NativeArray<float3> bounds,
            NativeArray<float3> emitterPos,
            NativeArray<float3> emitterHalfExtents,
            NativeArray<float> emitterRate,
            NativeArray<int> emitterMaxAlive,
            NativeArray<int> emitterAlive,
            NativeArray<float> emitterAccum,
            NativeArray<uint> emitterRng,
            NativeArray<int> emitterGen,
            NativeArray<EmitterOverrides> emitterOverrides,
            NativeArray<int> activeHandles)
        {
            int count = counters[0];
            int visCount = 0;
            float3 low = new(float.PositiveInfinity);
            float3 high = new(float.NegativeInfinity);
            float viewDistSq = p.ViewDistanceSq;
            bool cullByDistance = useCulling && viewDistSq > 0f;

            int i = 0;
            while (i < count)
            {
                float a = age[i] + dt;
                float l = life[i];
                int h = particleEmitter[i];
                bool validEmitter = (uint)h < (uint)emitterGen.Length && particleEmitterGen[i] == emitterGen[h];
                if (a >= l)
                {
                    if (validEmitter && emitterAlive[h] > 0)
                        emitterAlive[h] = emitterAlive[h] - 1;

                    int last = --count;
                    if (i != last)
                    {
                        pos[i] = pos[last];
                        vel[i] = vel[last];
                        age[i] = age[last];
                        life[i] = life[last];
                        size0[i] = size0[last];
                        rot[i] = rot[last];
                        rotSpeed[i] = rotSpeed[last];
                        seed[i] = seed[last];
                        color[i] = color[last];
                        particleEmitter[i] = particleEmitter[last];
                        particleEmitterGen[i] = particleEmitterGen[last];
                    }
                    continue;
                }

                float3 cp = pos[i];
                float3 cv = vel[i];
                float s = seed[i];

                float3 baseForce = p.BaseForce;
                float rawDrag = p.Drag;
                float windInf = p.WindInfluence;
                float flutterStr = p.FlutterStrength;
                float flutterFreq = p.FlutterFrequency;
                float pViewDistSq = viewDistSq;
                bool pCullDist = cullByDistance;
                if (validEmitter)
                {
                    EmitterOverrides ov = emitterOverrides[h];
                    if (ov.OverrideMotion != 0)
                    {
                        baseForce = ov.BaseForce;
                        rawDrag = ov.Drag;
                        windInf = ov.WindInfluence;
                        flutterStr = ov.FlutterStrength;
                        flutterFreq = ov.FlutterFrequency;
                    }
                    if (ov.OverrideViewDistance != 0)
                    {
                        pViewDistSq = ov.ViewDistanceSq;
                        pCullDist = useCulling && pViewDistSq > 0f;
                    }
                }

                bool hasDrag = rawDrag > 1e-4f;
                float drag = hasDrag ? rawDrag : 1f;
                float invDrag = 1f / drag;
                float dragBlend = hasDrag ? 1f - math.exp(-drag * dt) : 0f;

                float2 w = wind.Sample(cp.xz) + extraWind;
                float3 force = baseForce + new float3(w.x, 0f, w.y) * windInf;

                if (hasDrag)
                {
                    float phase = time * flutterFreq + s * TwoPi;
                    float3 flutter = new float3(
                        math.sin(phase) * flutterStr,
                        0f,
                        math.cos(phase * 0.73f + s * 11.3f) * flutterStr);
                    float3 targetVel = force * invDrag + flutter;
                    cv = math.lerp(cv, targetVel, dragBlend);
                }
                else
                {
                    cv += force * dt;
                }

                cp += cv * dt;
                float r = rot[i] + rotSpeed[i] * dt;
                float normAge = math.saturate(a / l);
                float sz = size0[i] * p.SizeCurve.Evaluate(normAge);

                pos[i] = cp;
                vel[i] = cv;
                age[i] = a;
                rot[i] = r;

                float absSz = math.abs(sz);
                bool visible = true;
                if (useCulling)
                {
                    if (pCullDist && math.distancesq(cp, cameraPos) > pViewDistSq)
                        visible = false;
                    else if (frustum.TestSphere(cp, absSz + frustumMargin) == FrustumTestResult.Outside)
                        visible = false;
                }

                if (visible)
                {
                    low = math.min(low, cp - absSz);
                    high = math.max(high, cp + absSz);
                    gpu[visCount++] = new ParticleGpuData
                    {
                        PosSize = new float4(cp, sz),
                        Color = color[i],
                        RotAgeSeed = new float4(r, normAge, s, cv.x * cv.x + cv.z * cv.z)
                    };
                }
                i++;
            }

            if (dt > 0f && count < capacity)
            {
                for (int d = 0; d < activeEmitterCount && count < capacity; d++)
                {
                    int h = activeHandles[d];
                    float3 ePos = emitterPos[h];
                    EmitterOverrides ov = emitterOverrides[h];
                    float eViewDistSq = ov.OverrideViewDistance != 0 ? ov.ViewDistanceSq : viewDistSq;
                    if (eViewDistSq > 0f && math.distancesq(ePos, cameraPos) > eViewDistSq)
                        continue;

                    int maxAlive = emitterMaxAlive[h];
                    int alive = emitterAlive[h];
                    float rate = emitterRate[h];
                    if (alive >= maxAlive || rate <= 0f)
                        continue;

                    float acc = emitterAccum[h] + rate * dt;
                    int toSpawn = (int)math.floor(acc);
                    if (toSpawn <= 0)
                    {
                        emitterAccum[h] = acc;
                        continue;
                    }

                    emitterAccum[h] = acc - toSpawn;
                    int roomEmitter = maxAlive - alive;
                    int roomPool = capacity - count;
                    int spawnCount = math.min(math.min(toSpawn, p.MaxSpawnPerEmitterStep), math.min(roomEmitter, roomPool));
                    uint rng = emitterRng[h];
                    float3 half = emitterHalfExtents[h];
                    int gen = emitterGen[h];

                    float2 lifeRange = ov.OverrideLifetime != 0 ? ov.LifetimeRange : p.LifetimeRange;
                    float2 sizeRange = ov.OverrideAppearance != 0 ? ov.SizeRange : p.SizeRange;
                    float2 rotRange = ov.OverrideAppearance != 0 ? ov.StartRotationRad : p.StartRotationRad;
                    float2 rotSpdRange = ov.OverrideAppearance != 0 ? ov.AngularVelocityRad : p.AngularVelocityRad;
                    float4 colMin = ov.OverrideAppearance != 0 ? ov.ColorMin : p.ColorMin;
                    float4 colMax = ov.OverrideAppearance != 0 ? ov.ColorMax : p.ColorMax;
                    float3 initVel = ov.OverrideMotion != 0 ? ov.InitialVelocity : float3.zero;
                    float3 initSpread = ov.OverrideMotion != 0 ? ov.InitialVelocitySpread : float3.zero;

                    for (int sp = 0; sp < spawnCount; sp++)
                    {
                        float3 offset = new float3(
                            (Next01(ref rng) * 2f - 1f) * half.x,
                            (Next01(ref rng) * 2f - 1f) * half.y,
                            (Next01(ref rng) * 2f - 1f) * half.z);
                        float3 pPos = ePos + offset;
                        float3 pVel = initVel + new float3(
                            (Next01(ref rng) * 2f - 1f) * initSpread.x,
                            (Next01(ref rng) * 2f - 1f) * initSpread.y,
                            (Next01(ref rng) * 2f - 1f) * initSpread.z);
                        float pLife = math.lerp(lifeRange.x, lifeRange.y, Next01(ref rng));
                        float pSize = math.lerp(sizeRange.x, sizeRange.y, Next01(ref rng));
                        float pRot = math.lerp(rotRange.x, rotRange.y, Next01(ref rng));
                        float pRotSpd = math.lerp(rotSpdRange.x, rotSpdRange.y, Next01(ref rng));
                        float pSeed = Next01(ref rng);
                        float4 pCol = math.lerp(colMin, colMax, Next01(ref rng));
                        float sz = pSize * p.SizeCurve.Evaluate(0f);

                        int idx = count++;
                        pos[idx] = pPos;
                        vel[idx] = pVel;
                        age[idx] = 0f;
                        life[idx] = pLife;
                        size0[idx] = pSize;
                        rot[idx] = pRot;
                        rotSpeed[idx] = pRotSpd;
                        seed[idx] = pSeed;
                        color[idx] = pCol;
                        particleEmitter[idx] = h;
                        particleEmitterGen[idx] = gen;

                        float absSz = math.abs(sz);
                        bool visible = true;
                        if (useCulling)
                        {
                            if (eViewDistSq > 0f && math.distancesq(pPos, cameraPos) > eViewDistSq)
                                visible = false;
                            else if (frustum.TestSphere(pPos, absSz + frustumMargin) == FrustumTestResult.Outside)
                                visible = false;
                        }

                        if (visible)
                        {
                            low = math.min(low, pPos - absSz);
                            high = math.max(high, pPos + absSz);
                            gpu[visCount++] = new ParticleGpuData
                            {
                                PosSize = new float4(pPos, sz),
                                Color = pCol,
                                RotAgeSeed = new float4(pRot, 0f, pSeed, pVel.x * pVel.x + pVel.z * pVel.z)
                            };
                        }
                    }

                    emitterAlive[h] = alive + spawnCount;
                    emitterRng[h] = rng;
                }
            }

            bounds[0] = low;
            bounds[1] = high;
            counters[0] = count;
            counters[1] = visCount;
        }
    }

    [BurstCompile(FloatPrecision.Low, FloatMode.Fast)]
    internal struct ParticleStepJob : IJob
    {
        public float Dt;
        public float Time;
        public float3 CameraPos;
        public float2 ExtraWind;
        public WindSampler Wind;
        public ParticleSimParams Params;
        public int Capacity;
        public int ActiveEmitterCount;
        public byte UseCulling;
        public Frustum6 Frustum;
        public float FrustumMargin;

        public NativeArray<float3> Pos;
        public NativeArray<float3> Vel;
        public NativeArray<float> Age;
        public NativeArray<float> Life;
        public NativeArray<float> Size0;
        public NativeArray<float> Rot;
        public NativeArray<float> RotSpeed;
        public NativeArray<float> Seed;
        public NativeArray<float4> Color;
        public NativeArray<int> ParticleEmitter;
        public NativeArray<int> ParticleEmitterGen;
        public NativeArray<ParticleGpuData> Gpu;
        public NativeArray<int> Counters;
        public NativeArray<float3> Bounds;

        [ReadOnly] public NativeArray<float3> EmitterPos;
        [ReadOnly] public NativeArray<float3> EmitterHalfExtents;
        [ReadOnly] public NativeArray<float> EmitterRate;
        [ReadOnly] public NativeArray<int> EmitterMaxAlive;
        public NativeArray<int> EmitterAlive;
        public NativeArray<float> EmitterAccum;
        public NativeArray<uint> EmitterRng;
        [ReadOnly] public NativeArray<int> EmitterGen;
        [ReadOnly] public NativeArray<EmitterOverrides> EmitterOverrides;
        [ReadOnly] public NativeArray<int> ActiveHandles;

        public void Execute()
        {
            ParticleStepMath.Execute(
                Dt, Time, CameraPos, ExtraWind, in Wind, in Params, Capacity, ActiveEmitterCount,
                UseCulling != 0, in Frustum, FrustumMargin,
                Pos, Vel, Age, Life, Size0, Rot, RotSpeed, Seed, Color,
                ParticleEmitter, ParticleEmitterGen, Gpu, Counters, Bounds,
                EmitterPos, EmitterHalfExtents, EmitterRate, EmitterMaxAlive, EmitterAlive,
                EmitterAccum, EmitterRng, EmitterGen, EmitterOverrides, ActiveHandles);
        }
    }
}
