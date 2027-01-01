using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace TheRavine.Generator
{
    public struct WeatherFieldParams
    {
        public float Virga;
        public float WetnessGain;
        public float WetnessDry;
        public float WetnessDryHeat;
        public float WetnessDryWind;
        public float CloudSpread;
        public float CloudBase;
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
    public struct WeatherFieldJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<float2> Position;
        [ReadOnly] public NativeArray<float> Radius;
        [ReadOnly] public NativeArray<float> Moisture;
        [ReadOnly] public NativeArray<float> Charge;
        [ReadOnly] public NativeArray<float> Age;
        [ReadOnly] public NativeArray<float> Life;
        public int Count;

        public NativeArray<float4> MapA;
        public NativeArray<int2> Keys;
        public int Side;
        public int2 Origin;
        public float Texel;
        public AirGrid Air;
        public float2 Wind;
        public float Heat;
        public float Dt;
        public WeatherFieldParams Rules;
        [ReadOnly] public NativeArray<float4> ChargeAnomalies;
        public int ChargeAnomalyCount;

        public void Execute(int slot)
        {
            int sx = slot % Side;
            int sz = slot / Side;
            int kx = Origin.x + Mod(sx - Origin.x, Side);
            int kz = Origin.y + Mod(sz - Origin.y, Side);

            float4 previous = MapA[slot];
            int2 key = new int2(kx, kz);
            if (Keys[slot].x != kx || Keys[slot].y != kz)
            {
                previous = float4.zero;
                Keys[slot] = key;
            }

            float2 p = (new float2(kx, kz) + 0.5f) * Texel;
            float dryness = 1f - previous.w;
            float rain = 0f, cloud = 0f, charge = 0f;

            for (int i = 0; i < Count; i++)
            {
                float envelope = WeatherMath.Envelope(Age[i], Life[i]);
                if (envelope <= 0f) continue;

                float radius = Radius[i];
                float distance = math.distance(p, Position[i]);
                if (distance >= radius * Rules.CloudSpread) continue;

                float moisture = Moisture[i];
                float cellCharge = Charge[i];
                float core = WeatherMath.Falloff(distance, radius) * envelope;
                rain += WeatherMath.GroundRain(moisture, Heat, dryness, Rules.Virga) * core;
                charge += cellCharge * core;
                cloud += WeatherMath.Falloff(distance, radius * Rules.CloudSpread) * envelope
                       * (Rules.CloudBase + (1f - Rules.CloudBase) * math.saturate(math.max(moisture, cellCharge)));
            }

            rain = math.saturate(rain);
            cloud = math.saturate(cloud);
            if (ChargeAnomalyCount > 0 && ChargeAnomalies.IsCreated)
            {
                float bias = 0f;
                for (int a = 0; a < ChargeAnomalyCount; a++)
                {
                    float4 an = ChargeAnomalies[a];
                    float dist = math.distance(p, an.xy);
                    if (dist < an.z) bias = math.max(bias, an.w * WeatherMath.Falloff(dist, an.z));
                }
                charge += bias;
            }
            charge = math.saturate(charge);
            float wet = WeatherMath.WetnessStep(previous.w, rain, Heat, math.length(Wind + Air.At(p)), Dt,
                Rules.WetnessGain, Rules.WetnessDry, Rules.WetnessDryHeat, Rules.WetnessDryWind);

            MapA[slot] = new float4(rain, cloud, charge, wet);
        }

        private static int Mod(int a, int n)
        {
            int m = a % n;
            return m < 0 ? m + n : m;
        }
    }
}
