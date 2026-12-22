#if UNITY_EDITOR || UNITY_ASSERTIONS || UNITY_ENABLE_CHECKS
using System;
using System.Collections.Generic;
using System.Globalization;
using Cysharp.Threading.Tasks;
using Unity.Mathematics;
using UnityEngine;

using TheRavine.EntityControl;
using TheRavine.EntityControl.Virology;
using TheRavine.EntitySystem.Biosphere;

namespace TheRavine.Base
{
    public class InfectCommand : IValidatedCommand
    {
        private const string Usage = "~infect <1..64> [длина 4..96] | me [длина 4..96]";
        private const int MinLength = 4;
        private const int DefaultLength = 12;

        public string Name => "~infect";
        public string ShortName => "~inf";
        public string Description => "Вводит случайный штамм ближайшим агентам или телу игрока: " + Usage;

        public bool Validate(CommandContext context)
        {
            if (!DebugCommandGate.TryEnter(context)) return false;
            if (ServiceLocator.Services.TryGet(out InfectionService _) && DebugCommandText.TryGetLocalPlayer(context, out _)) return true;
            context.Display("Вирусология или игрок ещё не инициализированы");
            return false;
        }

        public UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            bool self = args.Length > 1 && args[1] == "me";
            int count = 1;
            int length = DefaultLength;
            DebugArgError error = args.Length < 2 ? DebugArgError.Missing
                : args.Length > 3 ? DebugArgError.TooMany
                : self ? DebugArgError.None
                : DebugCommandArgs.ParseBounded(args[1], 1, DebugCommandArgs.MaxSpawn, out count);
            if (error == DebugArgError.None && args.Length == 3)
                error = DebugCommandArgs.ParseBounded(args[2], MinLength, InfectionService.PayloadCapacity, out length);
            if (error != DebugArgError.None)
            {
                context.Display(DebugCommandText.Describe(error, Usage));
                return UniTask.CompletedTask;
            }

            ServiceLocator.Services.TryGet(out InfectionService service);
            DebugCommandText.TryGetLocalPlayer(context, out PlayerEntity player);
            if (self)
            {
                context.Display(service.InjectStrain(player.GetEntityComponent<VirologyComponent>(), length, Seed())
                    ? "Штамм введён игроку"
                    : "Тело не приняло штамм");
                return UniTask.CompletedTask;
            }

            EntityManager manager = UnityEngine.Object.FindAnyObjectByType<EntityManager>();
            if (manager == null)
            {
                context.Display("Популяция недоступна");
                return UniTask.CompletedTask;
            }

            Vector3 at = player.GetEntityComponent<TransformComponent>().GetEntityPosition();
            float2 here = new float2(at.x, at.z);
            var nearest = new List<EntityModel>(manager.Entities);
            nearest.RemoveAll(e => e.IsDisposed || e.IsDeathPending);
            nearest.Sort((a, b) => math.distancesq(a.Position2D, here).CompareTo(math.distancesq(b.Position2D, here)));

            count = Math.Min(count, nearest.Count);
            int infected = 0;
            for (int i = 0; i < count; i++)
                if (service.InjectStrain(nearest[i], length, Seed())) infected++;
            context.Display($"Заражено агентов: {infected} из {count}");
            return UniTask.CompletedTask;
        }

        private static uint Seed() => (uint)RavineRandom.RangeInt(1, int.MaxValue);
    }

    internal static class DebugBiosphere
    {
        public static bool TryGet(CommandContext context, out BiosphereSystem biosphere)
        {
            EntityManager manager = UnityEngine.Object.FindAnyObjectByType<EntityManager>();
            biosphere = manager != null ? manager.Biosphere : null;
            if (biosphere != null) return true;
            context.Display("Биосфера не запущена");
            return false;
        }

        public static bool TryGetSpecies(BiosphereSystem biosphere, string text, out int species)
        {
            if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out species)) return species < biosphere.SpeciesDefined;
            for (species = 0; species < biosphere.SpeciesDefined; species++)
                if (biosphere.SpeciesName(species).Equals(text, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static void List(BiosphereSystem biosphere, CommandContext context)
        {
            context.Display("Виды клеток (номер, имя, живых клеток):");
            for (int k = 0; k < biosphere.SpeciesDefined; k++)
                context.Display($"  {k} {biosphere.SpeciesName(k)}: {biosphere.SpeciesCells(k)}");
        }
    }

    public class SeedCommand : IValidatedCommand
    {
        private const string Usage = "~seed <вид> [число 1..256] [радиус 1..200] | refill";
        private const int MaxCount = 256;
        private const float MaxRadius = 200f;

        public string Name => "~seed";
        public string ShortName => "~sd";
        public string Description => "Сеет клетки вида вокруг игрока, refill досевает все чанки; без аргументов список видов: " + Usage;

        public bool Validate(CommandContext context)
        {
            if (!DebugCommandGate.TryEnter(context)) return false;
            if (DebugCommandText.TryGetLocalPlayer(context, out _)) return true;
            context.Display("Игрок ещё не инициализирован");
            return false;
        }

        public UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            if (!DebugBiosphere.TryGet(context, out BiosphereSystem biosphere)) return UniTask.CompletedTask;
            if (args.Length == 1)
            {
                DebugBiosphere.List(biosphere, context);
                return UniTask.CompletedTask;
            }
            if (args.Length == 2 && args[1] == "refill")
            {
                biosphere.RequestReseedNow();
                context.Display("Чанки досеваются в следующем шаге биосферы");
                return UniTask.CompletedTask;
            }

            int count = 12;
            float radius = 8f;
            DebugArgError error = args.Length > 4 ? DebugArgError.TooMany : DebugArgError.None;
            if (error == DebugArgError.None && args.Length > 2) error = DebugCommandArgs.ParseBounded(args[2], 1, MaxCount, out count);
            if (error == DebugArgError.None && args.Length > 3) error = DebugCommandArgs.ParseFloat(args[3], 1f, MaxRadius, out radius);
            if (error != DebugArgError.None)
            {
                context.Display(DebugCommandText.Describe(error, Usage));
                return UniTask.CompletedTask;
            }
            if (!DebugBiosphere.TryGetSpecies(biosphere, args[1], out int species))
            {
                context.DisplayPlain($"Неизвестный вид: {args[1]}. Список: ~seed");
                return UniTask.CompletedTask;
            }

            DebugCommandText.TryGetLocalPlayer(context, out PlayerEntity player);
            Vector3 at = player.GetEntityComponent<TransformComponent>().GetEntityPosition();
            int queued = biosphere.SeedAround(at.x, at.z, species, count, radius, 0f);
            context.Display($"{biosphere.SpeciesName(species)}: посеяно {queued} из {count}, остальные попали в воду, полную очередь или незагруженный чанк");
            return UniTask.CompletedTask;
        }
    }

    public class KillSpeciesCommand : IValidatedCommand
    {
        private const string Usage = "~kill <вид> | all";

        public string Name => "~kill";
        public string ShortName => "~kl";
        public string Description => "Уничтожает вид клеток во всех загруженных чанках; без аргументов список видов: " + Usage;

        public bool Validate(CommandContext context) => DebugCommandGate.TryEnter(context);

        public UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            if (!DebugBiosphere.TryGet(context, out BiosphereSystem biosphere)) return UniTask.CompletedTask;
            if (args.Length == 1) DebugBiosphere.List(biosphere, context);
            else if (args.Length > 2) context.Display(DebugCommandText.Describe(DebugArgError.TooMany, Usage));
            else if (args[1] == "all")
            {
                biosphere.RequestKill((1u << biosphere.SpeciesDefined) - 1u);
                context.Display("Все виды клеток погибнут в следующем шаге биосферы");
            }
            else if (DebugBiosphere.TryGetSpecies(biosphere, args[1], out int species))
            {
                biosphere.RequestKill(1u << species);
                context.Display($"{biosphere.SpeciesName(species)}: вид погибнет в следующем шаге биосферы");
            }
            else context.DisplayPlain($"Неизвестный вид: {args[1]}. Список: ~kill");
            return UniTask.CompletedTask;
        }
    }

    public class ColonyCommand : IValidatedCommand
    {
        private const string Usage = "~colony [номер]";

        public string Name => "~colony";
        public string ShortName => "~col";
        public string Description => "Список колоний или состояние одной: " + Usage;

        public bool Validate(CommandContext context)
        {
            if (!DebugCommandGate.TryEnter(context)) return false;
            if (ServiceLocator.Services.TryGet(out ColonyRegistry _) && DebugCommandText.TryGetLocalPlayer(context, out _)) return true;
            context.Display("Колонии или игрок ещё не инициализированы");
            return false;
        }

        public UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            ServiceLocator.Services.TryGet(out ColonyRegistry colonies);
            if (args.Length == 1)
            {
                DebugCommandText.TryGetLocalPlayer(context, out PlayerEntity player);
                Vector3 at = player.GetEntityComponent<TransformComponent>().GetEntityPosition();
                for (int i = 0; i < colonies.Count; i++)
                {
                    ColonyState c = colonies[i];
                    string mark = c.IsWild ? " дикая" : player.Body != null && player.Body.Colony == c ? " (ваша)" : "";
                    context.Display($"  {c.ColonyId}{mark}: агентов {c.MemberCount}, запас {c.Nest.Storage:F0}, " +
                        $"до гнезда {math.distance(c.Nest.Position, new float2(at.x, at.z)):F0} м");
                }
                return UniTask.CompletedTask;
            }

            int id = 0;
            DebugArgError error = args.Length > 2 ? DebugArgError.TooMany : DebugCommandArgs.ParseBounded(args[1], 1, int.MaxValue, out id);
            if (error != DebugArgError.None)
            {
                context.Display(DebugCommandText.Describe(error, Usage));
                return UniTask.CompletedTask;
            }
            if (!colonies.TryGetById(id, out ColonyState colony))
            {
                context.Display($"Колонии {id} нет");
                return UniTask.CompletedTask;
            }

            NestState nest = colony.Nest;
            context.Display($"Колония {id}: гнездо x {nest.Position.x:F0}, z {nest.Position.y:F0}, радиус {nest.Radius:F0}, запас {nest.Storage:F0}, камень {nest.Stone:F0}");
            context.Display($"  агентов {colony.MemberCount}, взрослых {colony.AdultCount}, детей {colony.JuvenileCount}, гостей {colony.GuestCount}");
            context.Display($"  рабочих {colony.CasteCounts[(int)Caste.Worker]}, солдат {colony.CasteCounts[(int)Caste.Soldier]}, " +
                $"разведчиков {colony.CasteCounts[(int)Caste.Scout]}, нянек {colony.CasteCounts[(int)Caste.Nurse]}");
            context.Display($"  тревога {nest.Alarm:F2}, голод {nest.Hunger:F2}, опасность {nest.DangerAtNest:F2}, рождений {colony.Stats.Born}, смертей {colony.Stats.Died}");
            return UniTask.CompletedTask;
        }
    }

    public class SeasonCommand : IValidatedCommand
    {
        private const string Usage = "~season spring|summer|autumn|winter|<0..100>";

        public string Name => "~season";
        public string ShortName => "~sn";
        public string Description => "Переводит год на выбранную фазу до выхода из мира; без аргументов состояние: " + Usage;

        public bool Validate(CommandContext context)
        {
            if (!DebugCommandGate.TryEnter(context)) return false;
            if (ServiceLocator.Services.TryGet(out ColonyRegistry _)) return true;
            context.Display("Мир ещё не запущен");
            return false;
        }

        public UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            float now = (float)SimulationClock.TimeD;
            if (args.Length > 1)
            {
                float percent = 0f;
                DebugArgError error = DebugArgError.None;
                if (args.Length > 2) error = DebugArgError.TooMany;
                else switch (args[1])
                {
                    case "spring": percent = 0f; break;
                    case "summer": percent = 25f; break;
                    case "autumn": percent = 50f; break;
                    case "winter": percent = 75f; break;
                    default: error = DebugCommandArgs.ParseFloat(args[1], 0f, 100f, out percent); break;
                }
                if (error != DebugArgError.None)
                {
                    context.Display(DebugCommandText.Describe(error, Usage));
                    return UniTask.CompletedTask;
                }
                SeasonClock.SetPhase(percent * 0.01f, now);
            }

            context.Display($"Фаза года {SeasonClock.Phase(now) * 100f:F0} (весна 0, лето 25, осень 50, зима 75), " +
                $"тепло {SeasonClock.Value(now):F2}, зима {(SeasonClock.IsWinter(now) ? "да" : "нет")}, год {SimulationRules.Frame.SeasonPeriod:F0} с");
            return UniTask.CompletedTask;
        }
    }

    public class RulesCommand : IValidatedCommand
    {
        private const string Usage = "~rules find <часть имени> | get <имя> | set <имя> <число> | reset";
        private const int MaxShown = 20;
        private readonly List<string> _names = new();

        public string Name => "~rules";
        public string ShortName => "~rl";
        public string Description => "Правила симуляции текущего мира, ассет не меняется; без аргументов список изменённых: " + Usage;

        public bool Validate(CommandContext context)
        {
            if (!DebugCommandGate.TryEnter(context)) return false;
            if (ServiceLocator.Services.TryGet(out ColonyRegistry _)) return true;
            context.Display("Мир ещё не запущен");
            return false;
        }

        public UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            SimulationRules rules = SimulationRules.Active;
            string action = args.Length > 1 ? args[1] : null;
            if (action == null)
            {
                context.Display($"Изменено правил: {rules.LiveChanges.Count}. Использование: {Usage}");
                foreach (string name in rules.LiveChanges) Show(rules, name, context);
            }
            else if (action == "find" && args.Length == 3)
            {
                int total = SimulationRules.FindNames(args[2], _names, MaxShown);
                context.Display($"Найдено правил: {total}, показано {_names.Count}");
                foreach (string name in _names) Show(rules, name, context);
            }
            else if (action == "get" && args.Length == 3) Show(rules, args[2], context);
            else if (action == "set" && args.Length == 4) Set(rules, args[2], args[3], context);
            else if (action == "reset" && args.Length == 2) context.Display($"Возвращено правил: {rules.ResetLive()}");
            else context.Display("Использование: " + Usage);
            return UniTask.CompletedTask;
        }

        private static void Show(SimulationRules rules, string name, CommandContext context)
        {
            if (rules.TryRead(name, out object value, out bool live))
                context.Display($"  {name} = {Convert.ToString(value, CultureInfo.InvariantCulture)}{(live ? "" : " (только чтение)")}");
            else context.DisplayPlain($"Нет правила {name}, поиск: ~rules find <часть имени>");
        }

        private static void Set(SimulationRules rules, string name, string text, CommandContext context)
        {
            DebugArgError error = DebugCommandArgs.ParseFloat(text, float.MinValue, float.MaxValue, out float value);
            if (error != DebugArgError.None)
            {
                context.Display(DebugCommandText.Describe(error, Usage));
                return;
            }

            switch (rules.SetLive(name, value, out float applied))
            {
                case RuleEdit.Ok:
                    context.Display($"  {name} = {applied.ToString(CultureInfo.InvariantCulture)}");
                    context.Display("Действует со следующего такта; то, что система читает один раз при запуске мира, не изменится");
                    break;
                case RuleEdit.Unknown: context.DisplayPlain($"Нет правила {name}, поиск: ~rules find <часть имени>"); break;
                case RuleEdit.NotLive: context.Display("Целые числа и переключатели задают размеры буферов и состав систем, их меняет только ассет правил"); break;
                default: context.Display("Значение отрицательное или больше исходного в 100 раз"); break;
            }
        }
    }
}
#endif
