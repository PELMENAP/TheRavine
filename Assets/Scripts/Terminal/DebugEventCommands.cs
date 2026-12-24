#if UNITY_EDITOR || UNITY_ASSERTIONS || UNITY_ENABLE_CHECKS
using Cysharp.Threading.Tasks;
using Unity.Mathematics;
using UnityEngine;

using TheRavine.EntityControl;
using TheRavine.Generator;
using TheRavine.ViewControl;

namespace TheRavine.Base
{
    public class WeatherCommand : IValidatedCommand
    {
        private const string Usage = "~weather rain|storm|dry [радиус 1..2000] | strike [x z] | tornado | clear";
        private const float MaxRadius = 2000f;
        private const float StrikeAhead = 15f;
        private const float TornadoAhead = 200f;

        public string Name => "~weather";
        public string ShortName => "~wth";
        public string Description => "Дождь, гроза, сухая гроза над игроком, молния, смерч, рассеять облака; без аргументов состояние: " + Usage;

        public bool Validate(CommandContext context)
        {
            if (!DebugCommandGate.TryEnter(context)) return false;
            if (context.Generator?.Events?.Weather != null && DebugCommandText.TryGetLocalPlayer(context, out _)) return true;
            context.Display("Погода или игрок ещё не инициализированы");
            return false;
        }

        public UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            MapGenerator map = context.Generator;
            WeatherEvent weather = map.Events.Weather;
            DebugCommandText.TryGetLocalPlayer(context, out PlayerEntity player);
            Vector3 at = player.GetEntityComponent<TransformComponent>().GetEntityPosition();

            switch (args.Length > 1 ? args[1] : null)
            {
                case null:
                    float2 p = new float2(at.x, at.z);
                    context.Display($"Грозовых ячеек {weather.CellCount}, дождь {weather.RainAt(p):P0}, облачность {weather.CloudCoverAt(p):P0}, " +
                        $"заряд {weather.ChargeAt(p):P0}, влажность земли {weather.WetnessAt(p):P0}, " +
                        $"влажность воздуха {weather.HumidityAt(p):P0}, туман {weather.FogAt(p):P0}, " +
                        $"местный ветер {math.length(weather.WindAt(p)):F2}, давление {weather.PressureAt(p):F1}, смерчей {weather.TornadoCount}");
                    break;
                case "rain": Spawn(WeatherKind.Rain, args, map, at, context); break;
                case "storm": Spawn(WeatherKind.Thunderstorm, args, map, at, context); break;
                case "dry": Spawn(WeatherKind.DryThunderstorm, args, map, at, context); break;
                case "strike": Strike(args, map, weather, at, context); break;
                case "tornado":
                    float2 place = new float2(at.x, at.z) + ViewOrientation.Forward * TornadoAhead;
                    weather.RequestTornado(place);
                    context.Display($"Смерч: x {place.x:F0}, z {place.y:F0}");
                    break;
                case "clear":
                    weather.Disperse();
                    context.Display("Облака рассеиваются");
                    break;
                default:
                    context.Display("Использование: " + Usage);
                    break;
            }
            return UniTask.CompletedTask;
        }

        private static void Spawn(WeatherKind kind, string[] args, MapGenerator map, Vector3 at, CommandContext context)
        {
            float radius = 0f;
            if (args.Length > 2)
            {
                DebugArgError error = args.Length > 3 ? DebugArgError.TooMany : DebugCommandArgs.ParseFloat(args[2], 1f, MaxRadius, out radius);
                if (error != DebugArgError.None)
                {
                    context.Display(DebugCommandText.Describe(error, Usage));
                    return;
                }
            }
            context.Display(map.SpawnWeather(at, kind, radius) ? "Облако растёт над игроком" : "Нет свободной ячейки погоды, сначала ~weather clear");
        }

        private static void Strike(string[] args, MapGenerator map, WeatherEvent weather, Vector3 at, CommandContext context)
        {
            float2 point = new float2(at.x, at.z) + ViewOrientation.Forward * StrikeAhead;
            if (args.Length > 2)
            {
                DebugArgError error = args.Length < 4 ? DebugArgError.Missing
                    : args.Length > 4 ? DebugArgError.TooMany
                    : DebugCommandArgs.ParseCoordinate(args[2], at.x, out point.x);
                if (error == DebugArgError.None) error = DebugCommandArgs.ParseCoordinate(args[3], at.z, out point.y);
                if (error != DebugArgError.None)
                {
                    context.Display(DebugCommandText.Describe(error, Usage));
                    return;
                }
            }
            if (!map.TrySampleHeightBilinear(point.x, point.y, out _))
            {
                context.Display("Место ещё не загружено");
                return;
            }
            weather.RequestStrike(point);
            context.Display($"Молния: x {point.x:F0}, z {point.y:F0}");
        }
    }

    public class IgniteCommand : IValidatedCommand
    {
        private const string Usage = "~ignite [радиус 1..64]";
        private const int DefaultRadius = 6;

        public string Name => "~ignite";
        public string ShortName => "~ign";
        public string Description => "Поджигает до пяти горючих объектов рядом с игроком, радиус в клетках: " + Usage;

        public bool Validate(CommandContext context)
        {
            if (!DebugCommandGate.TryEnter(context)) return false;
            if (context.Generator?.Events?.Fire != null && DebugCommandText.TryGetLocalPlayer(context, out _)) return true;
            context.Display("Мир или игрок ещё не инициализированы");
            return false;
        }

        public UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            int radius = DefaultRadius;
            DebugArgError error = args.Length > 2 ? DebugArgError.TooMany
                : args.Length == 2 ? DebugCommandArgs.ParseBounded(args[1], 1, 64, out radius)
                : DebugArgError.None;
            if (error != DebugArgError.None)
            {
                context.Display(DebugCommandText.Describe(error, Usage));
                return UniTask.CompletedTask;
            }

            DebugCommandText.TryGetLocalPlayer(context, out PlayerEntity player);
            Vector3 at = player.GetEntityComponent<TransformComponent>().GetEntityPosition();
            context.Display($"Подожжено объектов: {context.Generator.IgniteAround(at, radius)}");
            return UniTask.CompletedTask;
        }
    }

    public class TimeCommand : IValidatedCommand
    {
        private const string Usage = "~time dawn|noon|dusk|midnight|<0..100> | speed <0.1..5>";

        public string Name => "~time";
        public string ShortName => "~tm";
        public string Description => "Фаза суток в процентах и скорость симуляции (до смены настроек мира); без аргументов состояние: " + Usage;

        public bool Validate(CommandContext context) => DebugCommandGate.TryEnter(context);

        public UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            if (args.Length == 1)
            {
                context.Display($"Фаза суток {WorldDayPhase.Value * 100f:F0}, скорость {SimulationClock.TimeScale:F1}, время симуляции {SimulationClock.TimeD:F0} с");
                return UniTask.CompletedTask;
            }

            if (args[1] == "speed")
            {
                float speed = 1f;
                DebugArgError speedError = args.Length < 3 ? DebugArgError.Missing
                    : args.Length > 3 ? DebugArgError.TooMany
                    : DebugCommandArgs.ParseFloat(args[2], WorldConfiguration.MinTimeScale, WorldConfiguration.MaxTimeScale, out speed);
                if (speedError != DebugArgError.None)
                {
                    context.Display(DebugCommandText.Describe(speedError, Usage));
                    return UniTask.CompletedTask;
                }
                SimulationClock.TimeScale = speed;
                context.Display($"Скорость симуляции: {speed:F1}");
                return UniTask.CompletedTask;
            }

            float percent = 0f;
            DebugArgError error = DebugArgError.None;
            const float noon = (DayConstants.DayStart + DayConstants.DayEnd) * 50f;
            if (args.Length > 2) error = DebugArgError.TooMany;
            else switch (args[1])
            {
                case "dawn": percent = DayConstants.DayStart * 100f; break;
                case "noon": percent = noon; break;
                case "dusk": percent = DayConstants.DayEnd * 100f; break;
                case "midnight": percent = noon - 50f; break;
                default: error = DebugCommandArgs.ParseFloat(args[1], 0f, 100f, out percent); break;
            }
            if (error != DebugArgError.None)
            {
                context.Display(DebugCommandText.Describe(error, Usage));
                return UniTask.CompletedTask;
            }

            context.Display(ServiceLocator.Services.TryGet(out DayCycle day) && day.SetPhase(percent * 0.01f)
                ? $"Фаза суток: {percent:F0}"
                : "Смена суток доступна только серверу");
            return UniTask.CompletedTask;
        }
    }
}
#endif
