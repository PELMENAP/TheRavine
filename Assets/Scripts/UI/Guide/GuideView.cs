using Unity.Mathematics;

// Texts of the guide: the reason first, then the act with its key. A key comes from KeyHints, never from here.
public static class GuideView
{
    public const int MaxText = 96;
    public const int MaxName = 24;

    private static readonly string[] Directions =
    {
        "впереди", "впереди справа", "справа", "сзади справа", "сзади", "сзади слева", "слева", "впереди слева",
    };

    public static string Direction(int sector) => Directions[(sector % 8 + 8) % 8];

    public static string Reason(GuideLesson lesson, in GuideFacts f) => lesson switch
    {
        GuideLesson.Move => "Вы управляете этим телом",
        GuideLesson.PickUp => "Предметы на земле можно подобрать",
        GuideLesson.Eat or GuideLesson.FindFood => "Тело голодно",
        GuideLesson.FindNest => "Можно вступить в колонию других существ",
        GuideLesson.JoinNest => "Колония привыкает к вам",
        GuideLesson.GetFood => "В колонии мало еды",
        GuideLesson.GetFuel or GuideLesson.SelectItem or GuideLesson.CarryHome or GuideLesson.Deposit =>
            lesson == GuideLesson.GetFuel || f.TaskKind == TaskKind.BringFuel ? "Гнезду нужно топливо для обогрева" : "В колонии мало еды",
        GuideLesson.Build or GuideLesson.BuildNoMaterial => "Колония строит укрытие",
        GuideLesson.Rest => "Тело ранено",
        GuideLesson.Board => "На доске видны нужды колонии",
        GuideLesson.Court => "После гибели вы продолжите род в теле потомка",
        GuideLesson.Skills => "Действия развивают навыки тела",
        GuideLesson.Chronicle => "Летопись хранит свершения рода",
        GuideLesson.Strike => "Вас атакуют",
        GuideLesson.Guard => "От удара можно защититься",
        GuideLesson.Terminal => "Здесь можно торговать вдали от колоний",
        GuideLesson.SlotMachine => "Игровой автомат из камня, веток и смолы",
        _ => string.Empty,
    };

    public static string Act(GuideLesson lesson, in GuideFacts f) => Cap(lesson switch
    {
        GuideLesson.Move => string.Concat(Key(HintAction.Move), " — ходьба, ведите мышью с зажатой левой кнопкой для обзора"),
        GuideLesson.PickUp => string.Concat(Key(HintAction.PickUp), " — подобрать предмет рядом"),
        GuideLesson.Eat => string.Concat(Key(HintAction.Inventory), " — сумка, правой кнопкой по предмету «", Name(f.FoodName, "еда"), "», затем «Использовать»"),
        GuideLesson.FindFood => string.Concat("Еда в ", Where(f.FoodDistance, f.FoodSector), ", ", Key(HintAction.Eat), " — съесть на месте"),
        GuideLesson.FindNest => string.Concat("Гнездо в ", Where(f.NestDistance, f.NestSector), ". Подойдите и останьтесь там"),
        GuideLesson.JoinNest => string.Concat("Побудьте в гнезде ещё ", Whole(f.JoinSecondsLeft).ToString(), " с"),
        GuideLesson.GetFood => string.Concat("Найдите ", Name(f.TaskItemName, "еду"), ", ", Key(HintAction.PickUp), " — подобрать"),
        GuideLesson.GetFuel => f.FuelSeen
            ? string.Concat("Топливо в ", Where(f.FuelDistance, f.FuelSector), ", ", Key(HintAction.PickUp), " — подобрать")
            : string.Concat("Ищите «", Name(f.FuelSourceName, "хворост"), "» под деревьями, ", Key(HintAction.PickUp), " — подобрать"),
        GuideLesson.SelectItem => string.Concat("Положите «", Name(f.TaskItemName, "предмет"), "» в нижний ряд и выберите клавишами 1–9"),
        GuideLesson.CarryHome => string.Concat("Отнесите в гнездо, ", Where(f.NestDistance, f.NestSector)),
        GuideLesson.Deposit => string.Concat(Key(HintAction.Deposit), " — передать предмет в руке гнезду"),
        GuideLesson.Build => string.Concat("Идите к метке, ", Where(f.SiteDistance, f.SiteSector), ". ", Key(HintAction.Build), " — поставить блок"),
        GuideLesson.BuildNoMaterial => string.Concat("Принесите «", Name(f.MaterialName, "блоки"), "», затем нажмите ", Key(HintAction.Build), " у метки"),
        GuideLesson.Rest => string.Concat(Key(HintAction.Rest), " — отдых и лечение, лучше в своём гнезде"),
        GuideLesson.Board => string.Concat("У доски в центре гнезда нажмите ", Key(HintAction.Board)),
        GuideLesson.Court => string.Concat(Key(HintAction.Court), " — ухаживать рядом со своими, чтобы завести потомство"),
        GuideLesson.Skills => string.Concat(Key(HintAction.Skills), " — навыки тела"),
        GuideLesson.Chronicle => string.Concat(Key(HintAction.Chronicle), " — свершения рода и последствия гибели"),
        GuideLesson.Strike => f.Touch
            ? "Коснитесь для удара, дважды для рывка. Удерживайте и отпустите на пике для усиления"
            : string.Concat(Key(HintAction.Strike), " — удар, ", Key(HintAction.Lunge), " — рывок. Для сильного удара отпустите на пике"),
        GuideLesson.Guard => f.Touch
            ? "Блок снижает урон вдвое. Уворот спасает или усиливает удар"
            : string.Concat(Key(HintAction.Guard), " — блок половины урона, ", Key(HintAction.Dodge), " — уворот с риском усилить удар"),
        GuideLesson.Terminal => string.Concat("Встаньте рядом, ", Key(HintAction.Market), " — открыть биржу"),
        GuideLesson.SlotMachine => string.Concat(Key(HintAction.Slot), " — игра против колонии или казны. В среднем ставки выше выигрыша"),
        _ => string.Empty,
    });

    // Two moments with one key read alike, so the text is built again only when the key changes.
    public static long TextKey(GuideLesson lesson, in GuideFacts f)
    {
        int sector = lesson switch
        {
            GuideLesson.FindFood => f.FoodSector,
            GuideLesson.FindNest or GuideLesson.CarryHome => f.NestSector,
            GuideLesson.Build => f.SiteSector,
            GuideLesson.GetFuel => f.FuelSector,
            _ => 0,
        };
        return ((long)lesson << 32) | ((long)(byte)f.TaskKind << 24) | ((long)(sector & 7) << 20) | (long)(uint)Whole(GuideRule.Remaining(lesson, in f))
            | (lesson == GuideLesson.GetFuel && f.FuelSeen ? 1L << 23 : 0L);
    }

    private static string Where(float distance, int sector) => string.Concat(Whole(distance).ToString(), " м ", Direction(sector));

    private static string Key(HintAction action) => KeyHints.Of(action).Keys;

    private static string Name(string name, string fallback)
        => string.IsNullOrWhiteSpace(name) ? fallback : name.Length <= MaxName ? name : name.Substring(0, MaxName);

    private static string Cap(string text) => text.Length <= MaxText ? text : text.Substring(0, MaxText);

    private static int Whole(float value) => math.isfinite(value) ? (int)math.round(math.clamp(value, 0f, 99999f)) : 0;
}
