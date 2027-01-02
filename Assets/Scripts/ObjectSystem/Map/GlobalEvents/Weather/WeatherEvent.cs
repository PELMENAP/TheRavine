using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;

using TheRavine.Base;
using TheRavine.Extensions;

namespace TheRavine.Generator
{
    public sealed partial class WeatherEvent : IMapEvent
    {
        private static readonly ProfilerMarker StepMarker = new("WeatherEvent.Step");
        private static readonly ProfilerMarker AirMarker = new("WeatherEvent.Air");

        private readonly GlobalMapEvents _events;
        private readonly MapGenerator _map;
        private readonly WeatherRules _rules;
        private readonly int _side;
        private readonly float _texel;
        private readonly float _invTexel;

        private NativeArray<float2> _position;
        private NativeArray<float> _radius;
        private NativeArray<float> _moisture;
        private NativeArray<float> _charge;
        private NativeArray<float> _age;
        private NativeArray<float> _life;
        // Velocity of a cell besides the common motion of the clouds: the local wind pushes it aside.
        private NativeArray<float2> _steer;
        private int _count;

        private NativeArray<float4> _mapA;
        private NativeArray<int2> _keys;
        private NativeArray<float2> _windFallback;
        private NativeArray<float4> _chargeAnomalies;
        private int _chargeAnomalyCount;
        private bool _chargeAnomalyOverflowLogged;
        private int2 _origin;
        private readonly AirField _air;

        private WindField _wind;
        private WeatherView _view;
        private CloudMotion _motion;
        private float2 _travel;
        private float _accumulator;
        private float _heat;
        private bool _disposed;

        private bool _disperse;
        // On a replica: how far the clock of the server is ahead.
        private double _clockLead;

        public WeatherRules Rules => _rules;
        public int Version { get; private set; }
        public int StepIndex { get; private set; }
        public float LastStep { get; private set; }
        public double StepTime { get; private set; }
        public CloudMotion Motion => _motion;
        public float Heat => _heat;
        public int CellCount => _count;
        public int Side => _side;
        public float TexelSize => _texel;
        public int2 Origin => _origin;
        public bool IsDisposed => _disposed;
        public NativeArray<float4>.ReadOnly Map => _mapA.AsReadOnly();
        // Null on a replica and before the first step: there is no local weather to read.
        public AirField Air => _disposed || !_air.Ready ? null : _air;
        public int AirSide => _air.Side;
        // Way of the clouds over the last step.
        public float2 LastTravel => _travel;

        public WeatherEvent(GlobalMapEvents events, MapGenerator map, WeatherRules rules)
        {
            _events = events;
            _map = map;
            _rules = rules;
            _side = math.max(rules.mapSide, 8);
            _texel = math.max(rules.texelSize, 1f);
            _invTexel = 1f / _texel;

            int cells = math.max(rules.maxCells, 1);
            _position = new NativeArray<float2>(cells, Allocator.Persistent);
            _radius = new NativeArray<float>(cells, Allocator.Persistent);
            _moisture = new NativeArray<float>(cells, Allocator.Persistent);
            _charge = new NativeArray<float>(cells, Allocator.Persistent);
            _age = new NativeArray<float>(cells, Allocator.Persistent);
            _life = new NativeArray<float>(cells, Allocator.Persistent);
            _steer = new NativeArray<float2>(cells, Allocator.Persistent);
            _air = new AirField(rules.airSide);

            int texels = _side * _side;
            _mapA = new NativeArray<float4>(texels, Allocator.Persistent);
            _keys = new NativeArray<int2>(texels, Allocator.Persistent);
            _windFallback = new NativeArray<float2>(1, Allocator.Persistent);
            _chargeAnomalies = new NativeArray<float4>(32, Allocator.Persistent);
            _strikes = new NativeArray<WeatherStrike>(math.max(rules.strikeHistory, 1), Allocator.Persistent);
            _strikeBounds = EmptyBounds;
            for (int i = 0; i < texels; i++) _keys[i] = new int2(int.MinValue, int.MinValue);
        }

        private static float4 EmptyBounds => new(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);

        public void AttachView(WeatherView view) => _view = view;

        public float2 CellPosition(int i) => _position[i];
        public float2 CellSteer(int i) => _steer[i];
        public float CellRadius(int i) => _radius[i];
        public float CellMoisture(int i) => _moisture[i];
        public float CellCharge(int i) => _charge[i];
        public float CellEnvelope(int i) => WeatherMath.Envelope(_age[i], _life[i]);
        public float CellEvaporation(int i)
            => WeatherMath.Evaporation(_heat, 1f - WetnessAt(_position[i]), _rules.virgaStrength);

        public float RainAt(float2 p) => _disposed ? 0f : BilinearA(p).x;
        public float CloudCoverAt(float2 p) => _disposed ? 0f : BilinearA(p).y;
        public void ClearChargeAnomalies()
        {
            _chargeAnomalyCount = 0;
            _chargeAnomalyOverflowLogged = false;
        }

        public bool AddChargeAnomaly(float2 position, float radius, float bias)
        {
            if (_disposed || !_chargeAnomalies.IsCreated || !(radius > 0f) || !(bias > 0f)) return false;
            if (_chargeAnomalyCount >= _chargeAnomalies.Length)
            {
                if (!_chargeAnomalyOverflowLogged)
                {
                    _chargeAnomalyOverflowLogged = true;
                    RavineLog.Warning($"[WeatherEvent] Charge anomaly buffer full ({_chargeAnomalies.Length}); extra anomalies are ignored");
                }
                return false;
            }
            _chargeAnomalies[_chargeAnomalyCount++] = new float4(position.x, position.y, radius, bias);
            return true;
        }

        public float ChargeBiasAt(float2 p)
        {
            if (_disposed || _chargeAnomalyCount <= 0 || !_chargeAnomalies.IsCreated) return 0f;
            float best = 0f;
            for (int i = 0; i < _chargeAnomalyCount; i++)
            {
                float4 an = _chargeAnomalies[i];
                float dist = math.distance(p, an.xy);
                if (dist < an.z) best = math.max(best, an.w * WeatherMath.Falloff(dist, an.z));
            }
            return best;
        }

        public float ChargeAt(float2 p) => _disposed ? 0f : math.saturate(BilinearA(p).z + ChargeBiasAt(p));
        public float WetnessAt(float2 p) => _disposed ? 0f : BilinearA(p).w;
        // What the weather adds to the prevailing wind, tornadoes aside. The whole wind is WindField.Read.
        public float2 WindAt(float2 p) => _disposed ? float2.zero : _air.Grid.At(p);
        public float PressureAt(float2 p) => _disposed ? 0f : _air.PressureAt(p);
        public float HumidityAt(float2 p) => _disposed ? 0f : _air.HumidityAt(p);
        public float FogAt(float2 p) => _disposed ? 0f : _air.FogAt(p);

        // Adds the weather to a sampler: the turn of the prevailing wind, the local flow and the tornadoes.
        // Between steps the pattern travels on with the clouds. A replica gets the prevailing wind and the tornadoes.
        public void Fill(ref WindSampler sampler)
        {
            if (_disposed) return;

            sampler.Params.dir = Prevailing(sampler.Params.dir, SimulationClock.TimeD);
            float since = (float)math.max(SimulationClock.TimeD - StepTime, 0d);
            FillTornadoes(ref sampler, since);
            if (!_air.Ready) return;

            sampler.Air = _air.Grid;
            sampler.Air.Origin += _motion.Velocity * since;
        }

        private float2 Prevailing(float2 wind, double now)
            => AirMath.Prevail(wind, now + _clockLead, _rules.prevailingVeer, _rules.prevailingSwing, _rules.prevailingSeconds);

        public bool Spawn(float2 position, float moisture, float charge, float radius, float life)
        {
            if (_disposed || _count >= _position.Length) return false;

            int i = _count++;
            _position[i] = position;
            _radius[i] = math.max(radius, 1f);
            _moisture[i] = math.saturate(moisture);
            _charge[i] = math.saturate(charge);
            _age[i] = 0f;
            _steer[i] = float2.zero;
            _life[i] = math.max(life, 1f);
            return true;
        }

        // Requests take effect in the next step: the state changes only there.
        public void Disperse() => _disperse = true;

        public void RequestStrike(float2 position)
        {
            _strikeRequest = position;
            _strikeRequested = true;
        }

        public void Step(double now, float dt)
        {
            if (_disposed) return;

            _accumulator += dt;
            if (_accumulator < _rules.stepInterval) return;
            float step = _accumulator;
            _accumulator = 0f;

            using (StepMarker.Auto())
            {
                StepTime = now;
                long chunk = _map.WindowCenter;
                float2 center = new float2(Position2Int.GetX(chunk) + 0.5f, Position2Int.GetY(chunk) + 0.5f) * MapGenerator.chunkSize;
                float half = _side * _texel * 0.5f;
                float area = math.min((_map.NalReach + 0.5f) * MapGenerator.chunkSize + _rules.spawnMargin, half);
                float limit = area + _rules.spawnMargin;

                float dayPhase = WorldDayPhase.Value;
                float season = _events.SeasonValue(now);
                bool winter = _events.IsWinter(now);
                _heat = WeatherMath.Heat(dayPhase, season, _rules);

                float2 wind = CurrentWind();
                if (_disperse) DisperseCells();
                _travel = AdvanceMotion(ref _motion, step);
                MoveAndAge(step, _travel, center, limit);
                SpawnStep(step, dayPhase, season, winter, wind, center, area, limit);
                AirStep(step, dayPhase, wind, chunk);
                StrikeStep(step);

                _origin = new int2((int)math.floor((center.x - half) * _invTexel), (int)math.floor((center.y - half) * _invTexel));
                new WeatherFieldJob
                {
                    Position = _position,
                    Radius = _radius,
                    Moisture = _moisture,
                    Charge = _charge,
                    Age = _age,
                    Life = _life,
                    Count = _count,
                    MapA = _mapA,
                    Keys = _keys,
                    Side = _side,
                    Origin = _origin,
                    Texel = _texel,
                    Air = _air.Grid,
                    Wind = wind,
                    Heat = _heat,
                    Dt = step,
                    Rules = new WeatherFieldParams
                    {
                        Virga = _rules.virgaStrength,
                        WetnessGain = _rules.wetnessGain,
                        WetnessDry = _rules.wetnessDryPerSecond,
                        WetnessDryHeat = _rules.wetnessDryHeat,
                        WetnessDryWind = _rules.wetnessDryWind,
                        CloudSpread = _rules.cloudSpread,
                        CloudBase = _rules.cloudBase
                    },
                    ChargeAnomalies = _chargeAnomalies,
                    ChargeAnomalyCount = _chargeAnomalyCount
                }.Schedule(_side * _side, 64).Complete();

                LastStep = step;
                StepIndex++;
                Version++;
            }
        }

        // One solve for all the chunks of the window: the wind of a chunk always fits the wind of its neighbours.
        private void AirStep(float step, float dayPhase, float2 wind, long chunk)
        {
            using (AirMarker.Auto())
            {
                var cells = new AirCells
                {
                    Position = _position,
                    Radius = _radius,
                    Moisture = _moisture,
                    Charge = _charge,
                    Age = _age,
                    Life = _life,
                    Count = _count
                };
                var clock = new AirClock
                {
                    Dt = step,
                    DayScale = WeatherMath.CloudDayScale(WorldDayPhase.Rate),
                    Chill = AirMath.Chill(dayPhase, _rules.chillPhase, _rules.chillWidth),
                    Prevailing = wind,
                    CloudTravel = _travel,
                    GroundTravel = wind * (_rules.groundDrift * step)
                };
                MoveTornadoes(step);
                _air.Step(new int2(Position2Int.GetX(chunk), Position2Int.GetY(chunk)), in cells, in clock, _rules.Air,
                    _mapA, _keys, _side, _texel, _tornadoCount);
                _air.SurveyLowland(_map, _rules.lowlandDepth);
                GrowTornadoes(step);
            }
        }

        private float2 CurrentWind()
        {
            if (_wind == null) ServiceLocator.Services.TryGet(out _wind);
            double now = SimulationClock.TimeD;
            WindSampler sampler = _wind != null
                ? _wind.GetSampler((float)now, _windFallback)
                : WindField.Constant(float2.zero, 0f, (float)now, _windFallback);
            sampler.Params.dir = Prevailing(sampler.Params.dir, now);
            return sampler.Mean;
        }

        // Replicas hold no weather state and integrate their own offset for the view with the same formula.
        public float2 AdvanceMotion(ref CloudMotion motion, float dt)
            => motion.Advance(WeatherMath.CloudTarget(CurrentWind(), _rules.driftFactor, WorldDayPhase.Rate),
                _rules.inertiaSeconds, dt);

        private void DisperseCells()
        {
            _disperse = false;
            for (int i = 0; i < _count; i++) _age[i] = WeatherMath.DispersedAge(_age[i], _life[i]);
        }

        private void MoveAndAge(float step, float2 travel, float2 center, float limit)
        {
            float reach = _rules.cloudSpread * math.max(1f, _rules.stormCloudScale);
            float carry = _rules.cloudSteer * WeatherMath.CloudTarget(1f, _rules.driftFactor, WorldDayPhase.Rate).x;
            float turn = 1f - math.exp(-step / math.max(_rules.inertiaSeconds, 0.1f));
            for (int i = _count - 1; i >= 0; i--)
            {
                float age = _age[i] + step;
                // As the common motion: moves with the old velocity, then relaxes.
                float2 position = _position[i] + travel + _steer[i] * step;
                float2 away = math.abs(position - center);
                if (age >= _life[i] || math.max(away.x, away.y) > limit + _radius[i] * reach)
                {
                    RemoveSwapBack(i);
                    continue;
                }
                _age[i] = age;
                _position[i] = position;
                _steer[i] = math.lerp(_steer[i], WindAt(position) * carry, turn);
            }
        }

        private void RemoveSwapBack(int index)
        {
            int last = --_count;
            if (index == last) return;
            _position[index] = _position[last];
            _radius[index] = _radius[last];
            _moisture[index] = _moisture[last];
            _charge[index] = _charge[last];
            _age[index] = _age[last];
            _life[index] = _life[last];
            _steer[index] = _steer[last];
        }

        private void SpawnStep(float step, float dayPhase, float season, bool winter, float2 wind,
            float2 center, float area, float limit)
        {
            float stormFactor = WeatherMath.EntropyFactor(WorldEntropy.Current, _rules.stormEntropyThreshold);
            float rate = WeatherMath.ConvectiveRate(_rules, dayPhase, season, winter) * stormFactor
                       + WeatherMath.StratiformRate(_rules, season, winter);
            float expected = rate * step * (1f / WeatherMath.SecondsPerHour);
            int spawns = (int)expected;
            if (RavineRandom.RangeFloat() < expected - spawns) spawns++;

            float2 up = -math.normalizesafe(wind);
            for (int n = 0; n < spawns && _count < _position.Length; n++)
            {
                // The most humid of a few places gets the cloud; in dry air it does not grow at all.
                float2 point = float2.zero;
                float humidity = -1f;
                for (int c = 0; c < _rules.cloudCandidates; c++)
                {
                    float2 candidate = SpawnPoint(up, center, area, limit);
                    float found = _air.Ready ? _air.HumidityAt(candidate) : _rules.cloudHumidityFull;
                    if (found <= humidity) continue;
                    humidity = found;
                    point = candidate;
                }
                if (RavineRandom.RangeFloat() >= math.smoothstep(_rules.cloudHumidityMin, _rules.cloudHumidityFull, humidity)) continue;

                float moisture = math.clamp(RavineRandom.RangeFloat(_rules.moistureMin, _rules.moistureMax)
                    + (humidity - _rules.cloudHumidityFull) * _rules.cloudHumidityGain, _rules.moistureMin, _rules.moistureMax);
                float charge = RavineRandom.RangeFloat(_rules.chargeMin, _rules.chargeMax) * WeatherMath.ChargeGrowth(_heat, winter, _rules) * math.saturate(stormFactor);
                float share = math.unlerp(_rules.moistureMin, _rules.moistureMax, moisture);
                float life = WeatherMath.Life(share, RavineRandom.RangeFloat(), _rules);
                float radius = RavineRandom.RangeFloat(_rules.radiusMin, _rules.radiusMax) * _rules.rainCloudSize;
                Spawn(point, moisture, charge, radius, life);
                if (_air.Ready) _air.DryOut(point, radius, _rules.cloudUptake);
            }
        }

        private float2 SpawnPoint(float2 up, float2 center, float area, float limit)
        {
            if (math.lengthsq(up) <= 0.5f || RavineRandom.RangeFloat() >= _rules.upwindShare)
                return center + new float2(RavineRandom.RangeFloat(-area, area), RavineRandom.RangeFloat(-area, area));

            float2 side = new float2(-up.y, up.x);
            float2 point = up * (area + RavineRandom.RangeFloat() * _rules.spawnMargin) + side * RavineRandom.RangeFloat(-area, area);
            return center + math.clamp(point, -limit, limit);
        }

        private float4 BilinearA(float2 p) => Bilinear(_mapA, p);

        private float4 Bilinear(NativeArray<float4> map, float2 p)
        {
            float2 g = p * _invTexel - 0.5f;
            float2 f = math.floor(g);
            float2 t = g - f;
            int x0 = (int)f.x;
            int z0 = (int)f.y;
            int xMax = _origin.x + _side - 1;
            int zMax = _origin.y + _side - 1;

            int xa = Wrap(math.clamp(x0, _origin.x, xMax));
            int xb = Wrap(math.clamp(x0 + 1, _origin.x, xMax));
            int za = Wrap(math.clamp(z0, _origin.y, zMax)) * _side;
            int zb = Wrap(math.clamp(z0 + 1, _origin.y, zMax)) * _side;

            float4 a = math.lerp(map[za + xa], map[za + xb], t.x);
            float4 b = math.lerp(map[zb + xa], map[zb + xb], t.x);
            return math.lerp(a, b, t.y);
        }

        private int Wrap(int key)
        {
            int m = key % _side;
            return m < 0 ? m + _side : m;
        }

        public void Render(Camera camera) => _view?.Render(camera);

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            _view?.Dispose();
            _view = null;
            if (_position.IsCreated) _position.Dispose();
            if (_radius.IsCreated) _radius.Dispose();
            if (_moisture.IsCreated) _moisture.Dispose();
            if (_charge.IsCreated) _charge.Dispose();
            if (_age.IsCreated) _age.Dispose();
            if (_life.IsCreated) _life.Dispose();
            if (_steer.IsCreated) _steer.Dispose();
            _air.Dispose();
            if (_mapA.IsCreated) _mapA.Dispose();
            if (_keys.IsCreated) _keys.Dispose();
            if (_windFallback.IsCreated) _windFallback.Dispose();
            if (_chargeAnomalies.IsCreated) _chargeAnomalies.Dispose();
            if (_strikes.IsCreated) _strikes.Dispose();
            _wind = null;
            _count = 0;
            _tornadoCount = 0;
        }
    }
}
