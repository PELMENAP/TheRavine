using System.Text;

public static class SkillGraphText
{
    public static string DisplayName(string name) => name switch
    {
        "Locomotion" => "Ходьба",
        "Sprint" => "Бег",
        "Endurance" => "Выносливость",
        "Strike" => "Удар",
        "Tempo" => "Темп",
        "Menace" => "Угроза",
        "Toughness" => "Стойкость",
        "Vitality" => "Живучесть",
        "Recovery" => "Отдых",
        "Reserves" => "Запасы",
        "Digestion" => "Пищеварение",
        "Scent" => "Чутьё",
        "Hauling" => "Перенос",
        "Storekeeping" => "Хранение",
        "Nursing" => "Забота",
        "Fertility" => "Плодовитость",
        "Flight" => "Полёт",
        "Swimming" => "Плавание",
        _ => name,
    };

    public static string ChannelLabel(SkillChannel channel) => channel switch
    {
        SkillChannel.Speed => "Скорость ходьбы",
        SkillChannel.RunSpeed => "Скорость бега",
        SkillChannel.MoveEnergyCost => "Расход энергии на ходьбу",
        SkillChannel.Attack => "Сила удара",
        SkillChannel.Cooldown => "Перерыв между ударами",
        SkillChannel.GroupBonus => "Бонус группы",
        SkillChannel.DamageTaken => "Получаемый урон",
        SkillChannel.Health => "Запас здоровья",
        SkillChannel.RestHeal => "Лечение в покое",
        SkillChannel.EnergyCapacity => "Запас энергии",
        SkillChannel.EatSpeed => "Скорость питания",
        SkillChannel.Detection => "Радиус обнаружения",
        SkillChannel.Carry => "Грузоподъёмность",
        SkillChannel.StoreEfficiency => "Эффективность хранения",
        SkillChannel.Feed => "Передача еды",
        SkillChannel.ReproduceCost => "Затраты на размножение",
        _ => string.Empty,
    };

    public static string Percent(float multiplier)
    {
        float change = (multiplier - 1f) * 100f;
        return (change >= 0f ? "+" : "-") + System.Math.Abs(change).ToString("0") + "%";
    }

    public static string ActionLabel(EntityAction action) => action switch
    {
        EntityAction.Idle => "покой",
        EntityAction.MoveTo => "движение",
        EntityAction.Attack => "атака",
        EntityAction.Eat => "питание",
        EntityAction.Reproduce => "забота о потомстве",
        EntityAction.Signal => "зов",
        EntityAction.Rest => "отдых",
        EntityAction.Give => "передача",
        EntityAction.Take => "подбор",
        EntityAction.Put => "размещение",
        EntityAction.MoveNest => "перенос гнезда",
        EntityAction.Build => "стройка",
        EntityAction.Craft => "изготовление",
        _ => "неизвестное действие",
    };

    // How many links can be added now, or how near the next one is.
    public static string BudgetLine(SkillGraphSnapshot snapshot)
        => snapshot.Available > 0
            ? "Доступно связей · " + snapshot.Available
            : "Развивайте навыки. До следующей связи пройдено " + (NextLinkShare(snapshot) * 100f).ToString("0") + "%";

    public static float NextLinkShare(SkillGraphSnapshot snapshot)
        => snapshot.NextPointPhi > 0f ? System.Math.Min(System.Math.Max(snapshot.PhiPeak / snapshot.NextPointPhi, 0f), 1f) : 0f;

    public static string StateLine(SkillGraphSnapshot snapshot, int slot) => snapshot.State[slot] switch
    {
        SkillVertexState.Silhouette or SkillVertexState.Island => "Нужна связь с изученным навыком",
        SkillVertexState.Pruned => "Уровень " + snapshot.Level[slot] + ", заморожен",
        _ => "Уровень " + snapshot.Level[slot],
    };

    // The calculation behind the level and the speed of training.
    public static string Numbers(SkillGraphSnapshot snapshot, int slot)
        => "Пик " + snapshot.Peak[slot].ToString("0.0") + ", нижний предел " + snapshot.Floor[slot].ToString("0.0") + "\n" +
           "Талант " + snapshot.Talent[slot].ToString("0.00") + "\n" +
           "Угасание в циклах ×" + snapshot.Decay[slot].ToString("0.00") + "\n" +
           "Рост в группе ×" + snapshot.CliqueBoost[slot].ToString("0.00") + "\n" +
           "  соседи ×" + snapshot.LogicBoost[slot].ToString("0.00") + "\n" +
           "  фокус ×" + snapshot.FocusBoost.ToString("0.00");

    public static string EffectLine(SkillAtlas atlas, SkillGraphSnapshot snapshot, int slot)
    {
        int skill = snapshot.Skill[slot];
        var channel = atlas.SkillAt(skill).Channel;
        if (channel == SkillChannel.None) return "Пока без прямого эффекта";

        var state = snapshot.State[slot];
        string label = ChannelLabel(channel);
        if (state != SkillVertexState.Open && state != SkillVertexState.Available) return label + " · не действует";
        return label + " " + Percent(snapshot.Effect[slot]) + "\nСледующий уровень " + Percent(snapshot.NextEffect[slot]);
    }

    public static string SourcesLine(SkillAtlas atlas, int skill)
    {
        var builder = new StringBuilder();
        for (int i = 0; i < atlas.XpSourceCount; i++)
        {
            ref readonly var source = ref atlas.XpSourceAt(i);
            if (source.Skill != skill) continue;
            if (builder.Length > 0) builder.Append(", ");
            builder.Append(ActionLabel((EntityAction)source.Action));
        }
        return builder.Length > 0 ? "Развитие · " + builder : "Нет действий для тренировки";
    }
}
