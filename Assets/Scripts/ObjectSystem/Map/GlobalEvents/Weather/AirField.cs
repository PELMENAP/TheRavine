using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace TheRavine.Generator
{
    public struct AirParams
    {
        public float Outflow;
        public float Inflow;
        public float UpdraftSize;
        public float FlowSeconds;
        public float MaxFlow;
        public float CloudSpread;
        public float CloudBase;

        public float PlanetSpin;
        public float SpinStretch;
        public float SpinDecay;
        public float MaxSpin;
        public float TornadoLift;
        public float TornadoSpin;

        public float HumidityBase;
        public float HumidityLowland;
        public float HumidityWet;
        public float HumiditySeconds;
        public float SaturationWarm;
        public float SaturationCold;
        public float CloudBlanket;
        public float FogGrow;
        public float FogBurn;
        public float FogCalm;
        public float FogMix;
        public float FogDry;
    }

    public struct AirCells
    {
        [ReadOnly] public NativeArray<float2> Position;
        [ReadOnly] public NativeArray<float> Radius;
        [ReadOnly] public NativeArray<float> Moisture;
        [ReadOnly] public NativeArray<float> Charge;
        [ReadOnly] public NativeArray<float> Age;
        [ReadOnly] public NativeArray<float> Life;
        public int Count;
    }

    public struct AirClock
    {
        public float Dt;
        // The climate runs with the day: 1 on a 600 s day.
        public float DayScale;
        public float Chill;
        public float2 Prevailing;
        // Travel of the clouds and of the air near the ground since the last step.
        public float2 CloudTravel;
        public float2 GroundTravel;
    }

    // The shared state of the weather around the window: wind, swirl, humidity and fog of every chunk, solved together.
    public sealed class AirField : IDisposable
    {
        public const float Spacing = MapGenerator.chunkSize;
        private const int LowlandPerStep = 64;
        private const float LowlandBlend = 0.3f;

        private readonly int _side;
        private NativeArray<float2> _flow, _flowBefore;
        private NativeArray<float2> _potential, _potentialBefore;
        // x: spin, y: humidity, z: fog, w: lowland share, -1 while unknown.
        private NativeArray<float4> _state, _stateBefore;
        private NativeArray<float4> _source;
        private NativeArray<float4> _tracks;
        private NativeArray<float> _fogPeak;
        private int2 _origin, _originBefore;
        private int _steps;
        private int _lowlandCursor;

        public int Side => _side;
        public bool Ready => _steps > 0;
        public float2 WorldOrigin => (float2)_origin * Spacing;
        public float FogPeak => _fogPeak[0];
        public NativeArray<float4>.ReadOnly State => _state.AsReadOnly();

        public AirGrid Grid => ToGrid(_flow, _origin);
        public AirGrid GridBefore => ToGrid(_flowBefore, _originBefore);

        // Entry t follows tornado t, the last one is the best place for a new one. xy: place, z: lift, w: spin.
        public NativeArray<float4> Tracks => _tracks;

        public AirField(int side)
        {
            _side = math.max(side, 8);
            int nodes = _side * _side;
            int padded = (_side + 2) * (_side + 2);
            _flow = new NativeArray<float2>(nodes, Allocator.Persistent);
            _flowBefore = new NativeArray<float2>(nodes, Allocator.Persistent);
            _potential = new NativeArray<float2>(padded, Allocator.Persistent);
            _potentialBefore = new NativeArray<float2>(padded, Allocator.Persistent);
            _state = new NativeArray<float4>(nodes, Allocator.Persistent);
            _stateBefore = new NativeArray<float4>(nodes, Allocator.Persistent);
            _source = new NativeArray<float4>(nodes, Allocator.Persistent);
            _tracks = new NativeArray<float4>(AirMath.MaxTornadoes + 1, Allocator.Persistent);
            _fogPeak = new NativeArray<float>(1, Allocator.Persistent);
        }

        private AirGrid ToGrid(NativeArray<float2> flow, int2 origin) => new()
        {
            Flow = flow,
            Origin = (float2)origin * Spacing,
            InvSpacing = 1f / Spacing,
            Side = Ready ? _side : 0
        };

        public void Step(int2 centerChunk, in AirCells cells, in AirClock clock, in AirParams rules,
            NativeArray<float4> weatherMap, NativeArray<int2> weatherKeys, int weatherSide, float weatherTexel, int tornadoes)
        {
            (_flow, _flowBefore) = (_flowBefore, _flow);
            (_potential, _potentialBefore) = (_potentialBefore, _potential);
            (_state, _stateBefore) = (_stateBefore, _state);
            _originBefore = _origin;
            _origin = centerChunk - _side / 2;

            int2 shift = _origin - _originBefore;
            new AirFieldJob
            {
                Cells = cells,
                Clock = clock,
                Rules = rules,
                Side = _side,
                Origin = _origin,
                Shift = shift,
                Fresh = !Ready || math.any(math.abs(shift) >= _side),
                Tornadoes = tornadoes,
                WeatherMap = weatherMap,
                WeatherKeys = weatherKeys,
                WeatherSide = weatherSide,
                InvTexel = 1f / weatherTexel,
                FlowBefore = _flowBefore,
                PotentialBefore = _potentialBefore,
                StateBefore = _stateBefore,
                Flow = _flow,
                Potential = _potential,
                State = _state,
                Source = _source,
                Tracks = _tracks,
                FogPeak = _fogPeak
            }.Schedule().Complete();
            _steps++;
        }

        // Low and wet ground feeds the fog. A few chunks per step, a random point each time, so the value nears the mean.
        public void SurveyLowland(MapGenerator map, float depth)
        {
            for (int n = 0; n < LowlandPerStep; n++)
            {
                int i = _lowlandCursor;
                _lowlandCursor = (_lowlandCursor + 1) % _state.Length;

                float x = (_origin.x + i % _side + RavineRandom.RangeFloat()) * Spacing;
                float z = (_origin.y + i / _side + RavineRandom.RangeFloat()) * Spacing;
                if (!map.TrySampleHeightBilinear(x, z, out float height)) continue;

                float lowland = math.saturate(1f - (height - map.WaterSurfaceY(z)) / math.max(depth, 1f));
                float4 state = _state[i];
                state.w = state.w < 0f ? lowland : math.lerp(state.w, lowland, LowlandBlend);
                _state[i] = state;
            }
        }

        // A new cloud takes its water from the air it grows in.
        public void DryOut(float2 position, float radius, float amount)
        {
            float2 at = position / Spacing - _origin - 0.5f;
            float reach = radius / Spacing;
            int2 min = math.clamp((int2)math.floor(at - reach), 0, _side - 1);
            int2 max = math.clamp((int2)math.ceil(at + reach), 0, _side - 1);
            for (int z = min.y; z <= max.y; z++)
            for (int x = min.x; x <= max.x; x++)
            {
                float4 state = _state[z * _side + x];
                state.y = math.max(state.y - amount * WeatherMath.Falloff(math.distance(at, new float2(x, z)), reach), 0f);
                _state[z * _side + x] = state;
            }
        }

        public float HumidityAt(float2 p) => StateAt(p).y;
        public float FogAt(float2 p) => StateAt(p).z;

        // Pressure over the prevailing one: high under a cloud that spreads air, low where air gathers or swirls.
        public float PressureAt(float2 p)
        {
            if (!Ready) return 0f;
            int2 node = math.clamp((int2)math.floor(p / Spacing) - _origin, 0, _side - 1);
            float2 potential = _potential[(node.y + 1) * (_side + 2) + node.x + 1];
            return potential.y - potential.x;
        }

        private float4 StateAt(float2 p)
        {
            if (!Ready) return float4.zero;
            float2 g = math.clamp(p / Spacing - _origin - 0.5f, 0f, _side - 1.001f);
            int2 i = (int2)g;
            float2 t = g - i;
            int row = i.y * _side + i.x;
            return math.lerp(math.lerp(_state[row], _state[row + 1], t.x),
                math.lerp(_state[row + _side], _state[row + _side + 1], t.x), t.y);
        }

        public void Dispose()
        {
            if (_flow.IsCreated) _flow.Dispose();
            if (_flowBefore.IsCreated) _flowBefore.Dispose();
            if (_potential.IsCreated) _potential.Dispose();
            if (_potentialBefore.IsCreated) _potentialBefore.Dispose();
            if (_state.IsCreated) _state.Dispose();
            if (_stateBefore.IsCreated) _stateBefore.Dispose();
            if (_source.IsCreated) _source.Dispose();
            if (_tracks.IsCreated) _tracks.Dispose();
            if (_fogPeak.IsCreated) _fogPeak.Dispose();
        }
    }

    // The wind is the gradient of one potential plus the swirl of another. Its divergence is fixed by the clouds alone,
    // so two winds cannot run into each other anywhere but under an updraft.
    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
    public struct AirFieldJob : IJob
    {
        // Red-black over-relaxation, warm-started from the last step.
        private const int Sweeps = 16;
        private const float Relaxation = 1.8f;
        private const int TrackMargin = 3;
        private const float TrackReach = 3f;
        private const float TrackSeparation = 5f;

        public AirCells Cells;
        public AirClock Clock;
        public AirParams Rules;
        public int Side;
        public int2 Origin;
        public int2 Shift;
        public bool Fresh;
        public int Tornadoes;

        [ReadOnly] public NativeArray<float4> WeatherMap;
        [ReadOnly] public NativeArray<int2> WeatherKeys;
        public int WeatherSide;
        public float InvTexel;

        [ReadOnly] public NativeArray<float2> FlowBefore;
        [ReadOnly] public NativeArray<float2> PotentialBefore;
        [ReadOnly] public NativeArray<float4> StateBefore;
        public NativeArray<float2> Flow;
        public NativeArray<float2> Potential;
        public NativeArray<float4> State;
        // x: divergence, y: spin, z: cloud cover.
        public NativeArray<float4> Source;
        public NativeArray<float4> Tracks;
        public NativeArray<float> FogPeak;

        public void Execute()
        {
            Gather();
            Transport();
            Solve();
            Blow();
            Climate();
            Track();
        }

        private float2 NodeWorld(int x, int z) => (new float2(Origin.x + x, Origin.y + z) + 0.5f) * AirField.Spacing;

        // Rain-cooled air falls out of a cloud and spreads, compared with the sky around: a uniform overcast moves nothing.
        private void Gather()
        {
            float coverSum = 0f, liftSum = 0f;
            for (int z = 0; z < Side; z++)
            for (int x = 0; x < Side; x++)
            {
                float2 p = NodeWorld(x, z);
                float cover = 0f, lift = 0f;
                for (int i = 0; i < Cells.Count; i++)
                {
                    float radius = Cells.Radius[i];
                    float distance = math.distance(p, Cells.Position[i]);
                    if (distance >= radius * Rules.CloudSpread) continue;

                    float charge = Cells.Charge[i];
                    float density = Rules.CloudBase + (1f - Rules.CloudBase) * math.max(Cells.Moisture[i], charge);
                    cover += WeatherMath.Falloff(distance, radius * Rules.CloudSpread)
                           * WeatherMath.Envelope(Cells.Age[i], Cells.Life[i]) * density;
                    lift += WeatherMath.Falloff(distance, radius * Rules.UpdraftSize)
                          * AirMath.Updraft(Cells.Age[i], Cells.Life[i]) * charge;
                }

                cover = math.saturate(cover);
                lift *= Rules.Inflow;
                coverSum += cover;
                liftSum += lift;
                Source[z * Side + x] = new float4(lift, 0f, cover, 0f);
            }

            float inv = 1f / (Side * Side);
            float meanCover = coverSum * inv;
            float meanLift = liftSum * inv;
            float outflow = Rules.Outflow * (1f - meanCover);
            for (int i = 0; i < Source.Length; i++)
            {
                float4 s = Source[i];
                s.x = outflow * (s.z - meanCover) - s.x + meanLift;
                Source[i] = s;
            }
        }

        // The last step moves into the new window with the clouds, humidity and fog with the air near the ground.
        private void Transport()
        {
            float2 cloud = Shift - Clock.CloudTravel / AirField.Spacing;
            float2 ground = Shift - Clock.GroundTravel / AirField.Spacing;
            int padded = Side + 2;

            for (int z = 0; z < Side; z++)
            for (int x = 0; x < Side; x++)
            {
                int i = z * Side + x;
                float4 state = new float4(0f, Rules.HumidityBase, 0f, -1f);
                float2 flow = float2.zero;
                float2 potential = float2.zero;

                if (!Fresh)
                {
                    float2 at = new float2(x, z);
                    float2 g = at + cloud;
                    if (math.all(g >= 0f) && math.all(g <= Side - 1))
                    {
                        Locate(g, out int2 n, out float2 t);
                        int row = n.y * Side + n.x;
                        flow = math.lerp(math.lerp(FlowBefore[row], FlowBefore[row + 1], t.x),
                            math.lerp(FlowBefore[row + Side], FlowBefore[row + Side + 1], t.x), t.y);
                        state.x = math.lerp(math.lerp(StateBefore[row].x, StateBefore[row + 1].x, t.x),
                            math.lerp(StateBefore[row + Side].x, StateBefore[row + Side + 1].x, t.x), t.y);
                        int wide = (n.y + 1) * padded + n.x + 1;
                        potential = math.lerp(math.lerp(PotentialBefore[wide], PotentialBefore[wide + 1], t.x),
                            math.lerp(PotentialBefore[wide + padded], PotentialBefore[wide + padded + 1], t.x), t.y);
                    }

                    g = at + ground;
                    if (math.all(g >= -1f) && math.all(g <= Side))
                    {
                        Locate(math.clamp(g, 0f, Side - 1), out int2 n, out float2 t);
                        int row = n.y * Side + n.x;
                        state.yz = math.lerp(math.lerp(StateBefore[row].yz, StateBefore[row + 1].yz, t.x),
                            math.lerp(StateBefore[row + Side].yz, StateBefore[row + Side + 1].yz, t.x), t.y);
                    }

                    int2 same = new int2(x, z) + Shift;
                    if (math.all(same >= 0) && math.all(same < Side)) state.w = StateBefore[same.y * Side + same.x].w;
                }

                float4 source = Source[i];
                state.x = AirMath.SpinStep(state.x, source.x, Rules.PlanetSpin, Rules.SpinStretch, Rules.SpinDecay, Rules.MaxSpin, Clock.Dt);
                source.y = state.x;
                Source[i] = source;
                State[i] = state;
                Flow[i] = flow;
                Potential[(z + 1) * padded + x + 1] = potential;
            }
        }

        private void Locate(float2 g, out int2 node, out float2 t)
        {
            node = math.min((int2)g, Side - 2);
            t = g - node;
        }

        // The rim of the padded array stays zero: the field is quiet outside the window.
        private void Solve()
        {
            int padded = Side + 2;
            for (int sweep = 0; sweep < Sweeps; sweep++)
            for (int color = 0; color < 2; color++)
            for (int z = 0; z < Side; z++)
            for (int x = (z + color) & 1; x < Side; x += 2)
            {
                int i = (z + 1) * padded + x + 1;
                float2 sum = Potential[i - 1] + Potential[i + 1] + Potential[i - padded] + Potential[i + padded];
                float2 value = Potential[i];
                Potential[i] = value + Relaxation * ((sum - Source[z * Side + x].xy) * 0.25f - value);
            }
        }

        private void Blow()
        {
            int padded = Side + 2;
            float blend = 1f - math.exp(-Clock.Dt / math.max(Rules.FlowSeconds, 0.05f));
            for (int z = 0; z < Side; z++)
            for (int x = 0; x < Side; x++)
            {
                int i = (z + 1) * padded + x + 1;
                float2 east = (Potential[i + 1] - Potential[i - 1]) * 0.5f;
                float2 north = (Potential[i + padded] - Potential[i - padded]) * 0.5f;
                float2 target = new float2(east.x - north.y, north.x + east.y);
                float speed = math.length(target);
                if (speed > Rules.MaxFlow) target *= Rules.MaxFlow / speed;

                int node = z * Side + x;
                Flow[node] = math.lerp(Flow[node], target, blend);
            }
        }

        private void Climate()
        {
            float dt = Clock.Dt * Clock.DayScale;
            float keep = math.exp(-dt / math.max(Rules.HumiditySeconds, 0.1f));
            float peak = 0f;
            for (int z = 0; z < Side; z++)
            for (int x = 0; x < Side; x++)
            {
                int i = z * Side + x;
                float4 state = State[i];
                float cover = Source[i].z;
                float target = Rules.HumidityBase + Rules.HumidityLowland * math.max(state.w, 0f) + Rules.HumidityWet * WetAt(NodeWorld(x, z));
                state.y = math.lerp(target, state.y, keep);

                float saturation = AirMath.Saturation(Rules.SaturationWarm, Rules.SaturationCold, Clock.Chill, cover, Rules.CloudBlanket);
                state.z = AirMath.FogStep(state.z, state.y, saturation, Clock.Chill, math.length(Clock.Prevailing + Flow[i]), dt,
                    Rules.FogGrow, Rules.FogBurn, Rules.FogCalm, Rules.FogMix, Rules.FogDry);
                peak = math.max(peak, state.z);
                State[i] = state;
            }
            FogPeak[0] = peak;
        }

        private float WetAt(float2 p)
        {
            int2 key = (int2)math.floor(p * InvTexel);
            int2 slot = key % WeatherSide;
            slot += math.select(int2.zero, new int2(WeatherSide), slot < 0);
            int i = slot.y * WeatherSide + slot.x;
            return math.all(WeatherKeys[i] == key) ? WeatherMap[i].w : 0f;
        }

        private void Track()
        {
            int last = Tracks.Length - 1;
            for (int t = 0; t < Tornadoes; t++)
            {
                float2 at = Tracks[t].xy / AirField.Spacing - Origin - 0.5f;
                Tracks[t] = Strongest(at, TrackReach, 0f, 0f, 0);
            }
            Tracks[last] = Strongest(new float2(Side * 0.5f), Side, Rules.TornadoLift, Rules.TornadoSpin, Tornadoes);
        }

        // Centre of the strongest rising swirl near a node position, zero lift when there is none.
        private float4 Strongest(float2 near, float reach, float minLift, float minSpin, int avoid)
        {
            float best = 0f;
            int2 at = default;
            for (int z = TrackMargin; z < Side - TrackMargin; z++)
            for (int x = TrackMargin; x < Side - TrackMargin; x++)
            {
                float4 s = Source[z * Side + x];
                float score = math.max(-s.x, 0f) * s.y;
                if (score <= best || -s.x < minLift || s.y < minSpin || math.distance(near, new float2(x, z)) > reach) continue;

                bool taken = false;
                for (int t = 0; t < avoid; t++)
                    taken |= math.distance(Tracks[t].xy, NodeWorld(x, z)) < TrackSeparation * AirField.Spacing;
                if (taken) continue;

                best = score;
                at = new int2(x, z);
            }
            if (!(best > 0f)) return new float4((near + Origin + 0.5f) * AirField.Spacing, 0f, 0f);

            float2 centre = float2.zero;
            float total = 0f;
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                float4 s = Source[(at.y + dz) * Side + at.x + dx];
                float weight = math.max(-s.x, 0f) * s.y;
                centre += NodeWorld(at.x + dx, at.y + dz) * weight;
                total += weight;
            }
            float4 peak = Source[at.y * Side + at.x];
            return new float4(centre / total, -peak.x, peak.y);
        }
    }
}
