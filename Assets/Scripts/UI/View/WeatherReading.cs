using Unity.Mathematics;
using TheRavine.Generator;

namespace TheRavine.EntityControl
{
    // Local weather reading sampled strictly from AirField at a single body position (no global storm reveal).
    public readonly struct WeatherReading
    {
        public readonly bool Ready;
        public readonly float Pressure;
        public readonly float WindSpeed;
        public readonly float WindAngleDeg;
        public readonly float Humidity;
        public readonly float Fog;

        public WeatherReading(bool ready, float pressure, float windSpeed, float windAngleDeg, float humidity, float fog)
        {
            Ready = ready;
            Pressure = pressure;
            WindSpeed = windSpeed;
            WindAngleDeg = windAngleDeg;
            Humidity = humidity;
            Fog = fog;
        }

        public static WeatherReading Sample(AirField air, float2 at)
        {
            if (air == null || !air.Ready) return default;
            float pressure = air.PressureAt(at);
            float2 wind = air.Grid.At(at);
            float speed = math.length(wind);
            float angle = speed > 1e-4f ? math.degrees(math.atan2(wind.y, wind.x)) : 0f;
            return new WeatherReading(true, pressure, speed, angle, air.HumidityAt(at), air.FogAt(at));
        }

        public string Format()
        {
            if (!Ready) return "--";
            return $"P {Pressure:+0.0;-0.0;0.0} | W {WindSpeed:0.0} ({WindAngleDeg:0}°) | H {Humidity * 100f:0}% | F {Fog * 100f:0}%";
        }
    }
}
