using TheRavine.EntityControl;

namespace TheRavine.Inventory
{
    public static class HudText
    {
        public const string HeirContinues = "Вы продолжаете род в теле потомка";
        public const string NoHeir = "Род прервался. Новая жизнь начнётся в другом месте.";
        public const string UnknownCause = "причина неизвестна";
        public static readonly string ColdAtNight = string.Concat(
            "Ночью вне гнезда холодно. ",
            KeyHints.Of(HintAction.BodyReadings).Keys, " — показатели тела, ",
            KeyHints.Of(HintAction.Deposit).Keys, " — отдать гнезду топливо, пищу или камень.");

        private static readonly string[] DeathCauses =
        {
            "убийство",
            "голод",
            "болезнь",
            "отравление",
            "старость",
            "пожар",
            "ветер",
            "молния"
        };

        public const string AgeMature = "Зрелость";
        public const string AgeOld = "Старость";
        public const string AgeNearLimit = "Близок предел возраста";
        public const string NestPrefix = "Гнездо \u00B7 Колония ";

        public const string Hurt = "Тело ранено";

        public const string NotHungry = "Голода нет";
        public const string NotEdible = "Несъедобно";
        public const string CannotEat = "Сейчас нельзя есть";

        public static string EatRefusal(byte result) => (EatResult)result switch
        {
            EatResult.Full => NotHungry,
            EatResult.NotFood => NotEdible,
            _ => CannotEat,
        };

        public static bool ForageIsQuiet(byte result) => PlayerForaging.Fed((ForageResult)result);

        public static string ForageText(byte result) => (ForageResult)result switch
        {
            ForageResult.Plant => "Съедено растение",
            ForageResult.Meat => "Съедено мясо",
            ForageResult.Hunted => "Удачная охота",
            ForageResult.Store => "Еда из своего гнезда",
            ForageResult.Raid => "Еда из чужого гнезда",
            ForageResult.Missed => "Добыча ускользнула",
            ForageResult.Full => NotHungry,
            ForageResult.Poisonous => "Здесь только ядовитая пища",
            ForageResult.KeptForYoung => "Эта еда оставлена детёнышам",
            ForageResult.StoreEmpty => "В гнезде нет запасов",
            ForageResult.Nothing => "Рядом нет еды",
            _ => CannotEat,
        };

        public const string UnknownResult = "неизвестный результат";

        public const string FellApart = "Детали с изъяном рассыпались";

        public static string WornOut(string title, bool flame) => $"{title ?? UnknownResult} {(flame ? "— выгорело" : "— поломка")}";

        public static string TakenApart(string title, int units)
            => $"{title ?? UnknownResult} · разобрано \u00B7 {(units > 0 ? $"возврат {units}" : "ничего не осталось")}";

        // What a known recipe says before the attempt: the match to expect and where its target lies on the axes it weighs.
        public static string Foreseen(string title, int match, in CraftCatalog.Attractor recipe)
        {
            var text = new System.Text.StringBuilder($"{title ?? UnknownResult} \u00B7 {match} % ожидается\nЦель ·");
            for (int i = 0; i < MaterialVector.Axes; i++)
                if (recipe.Weights[i] > 0f) text.Append($" {CraftView.AxisName(i)} {UnityEngine.Mathf.RoundToInt(100f * recipe.Target[i])}");
            return text.ToString();
        }

        private static readonly string[] Defects =
        {
            "хрупкость", "тупая кромка", "спутывание", "крошится", "перегрев", "слабо горит", "избыток проводимости", "низкая проводимость",
            "токсичность", "инертность", "тяжесть", "слишком лёгкий",
        };

        // What came out, without the match.
        public static string CraftHead(in CraftOutcome outcome, string title, in SimulationRules.RulesFrame r)
            => outcome.Made ? string.Concat(title ?? UnknownResult, outcome.Units > 1 ? $" x{outcome.Units}" : string.Empty)
                : outcome.Match >= r.CraftRoughFrom ? "Мало материала" : "Лом";

        // Product, match and what is furthest off; a sound match needs no diagnosis.
        public static string CraftResult(in CraftOutcome outcome, string title, in SimulationRules.RulesFrame r)
        {
            if (outcome.Refused) return CraftRefusalText(outcome.Refusal);
            string match = $"{CraftHead(in outcome, title, in r)} \u00B7 {outcome.Match} %";
            string diagnosis = CraftView.Diagnosis(in outcome, in r);
            return diagnosis.Length == 0 ? match : $"{match} \u00B7 {diagnosis}";
        }

        // The axis, how far it is off and what that does to a thing.
        public static string Diagnosis(byte defect, float error)
            => Diagnosis(defect, System.Math.Abs(error).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));

        // A thing keeps only the side its axis is off to.
        public static string Diagnosis(byte defect) => Diagnosis(defect, string.Empty);

        private static string Diagnosis(byte defect, string size)
        {
            if (defect == 0 || defect > ItemQuality.MaxDefect) return string.Empty;
            int axis = (int)CraftLaw.AxisOf(defect);
            bool excess = CraftLaw.IsExcess(defect);
            return $"{CraftView.AxisName(axis)} {(excess ? "+" : "\u2212")}{size} \u00B7 {Defects[2 * axis + (excess ? 0 : 1)]}";
        }

        // The line a flawed thing adds to its description; nothing for a sound one.
        public static string Quality(ItemQuality quality)
            => quality.IsSound ? string.Empty : $"Совпадение {100 - quality.Flaw} % \u00B7 {Diagnosis(quality.Defect)}";

        public static string CraftRefusalText(CraftRefusal refusal) => refusal switch
        {
            CraftRefusal.Dead => "Тело пока не может мастерить",
            CraftRefusal.Busy => "Предыдущая попытка ещё не завершена",
            CraftRefusal.BadMix => "Нужно хотя бы две единицы",
            CraftRefusal.NotMaterial => "Один из предметов непригоден",
            CraftRefusal.NoStock => "Не хватает материалов",
            CraftRefusal.NoAmbient => "Здесь нет ни очага, ни мороза",
            CraftRefusal.Tired => "Мало энергии для изготовления",
            CraftRefusal.NoRoom => "Освободите ячейку",
            CraftRefusal.NotProduct => "Предмет не рукотворный",
            CraftRefusal.Off => "В этом мире изготовление отключено",
            _ => "Изготовление ещё недоступно",
        };

        public static string BuildResult(byte result) => (PlayerBuildResult)result switch
        {
            PlayerBuildResult.Placed => "Блок поставлен",
            PlayerBuildResult.Mended => "Блок починен",
            PlayerBuildResult.Rate => "Слишком много запросов на стройку",
            PlayerBuildResult.Inactive => "Тело пока не может строить",
            PlayerBuildResult.NoColony => "Нет колонии для строительства",
            PlayerBuildResult.NotReady => "Строительство пока недоступно",
            PlayerBuildResult.NoSite => "Нет площадки для стройки",
            PlayerBuildResult.NoMaterial => "Нет стройматериала",
            PlayerBuildResult.NoEnergy => "Мало энергии для стройки",
            PlayerBuildResult.Refused => "Здесь нельзя строить",
            _ => UnknownResult,
        };

        public static bool BuildIsQuiet(byte result) => result == (byte)PlayerBuildResult.Placed || result == (byte)PlayerBuildResult.Mended;

        public static string MarkResult(byte kind, bool ok) => (TaskKind)kind switch
        {
            TaskKind.BringFuel => ok ? "Задача на топливо отмечена" : "Здесь нельзя отметить топливо",
            TaskKind.BringFood => ok ? "Задача на еду отмечена" : "Здесь нельзя отметить еду",
            _ => UnknownResult,
        };

        public const string NothingHeld = "Выберите топливо, еду или камень в нижнем ряду";
        public const string RestHungry = "Голод мешает отдыху";
        public const string ChildBorn = "Родился детёныш";

        public static string DepositResult(byte result) => (FuelDepositResult)result switch
        {
            FuelDepositResult.Ok => "Передано гнезду",
            FuelDepositResult.Dead => "Тело пока не может передать предмет",
            FuelDepositResult.NoColony => "Побудьте в гнезде, чтобы вступить в колонию",
            FuelDepositResult.NotAtNest => "Гнездо слишком далеко",
            FuelDepositResult.NotFuel => "Гнездо принимает топливо, безопасную еду и камень",
            FuelDepositResult.NoStock => "Нечего передать",
            FuelDepositResult.NotReady => "Гнездо пока не принимает вещи",
            FuelDepositResult.Flawed => "Гнездо хранит только вещи без изъянов",
            _ => UnknownResult,
        };

        public static bool DepositIsQuiet(byte result) => result == (byte)FuelDepositResult.Ok;

        public static string CourtRefusal(byte result) => string.Concat("Ухаживание невозможно — ", BodyReasonsView.CourtResultText(result));

        public static string Birth(byte outcome) => outcome == BirthOutcome.Born
            ? ChildBorn
            : string.Concat("Детёныш не родился — ", BodyReasonsView.BirthText((byte)CourtResult.Queued, outcome));

        public static string NestEntered(int colonyId) => string.Concat(NestPrefix, ColonyPhenotype.Code(colonyId));

        public static string AgeMilestone(int index) => index switch
        {
            0 => AgeMature,
            1 => AgeOld,
            2 => AgeNearLimit,
            _ => string.Empty,
        };

        public static string CauseName(byte cause) =>
            cause < DeathCauses.Length ? DeathCauses[cause] : UnknownCause;

        public static string Succession(bool heirFound, byte cause) =>
            string.Concat("Вы погибли (", CauseName(cause), "). ", heirFound ? HeirContinues : NoHeir);
    }
}
