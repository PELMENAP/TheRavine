using System.Globalization;

// What the market panel shows of the deals: texts, what a row allows and the request a confirmation sends. No elements here.
public static class DealPanelView
{
    public const int MaxActions = 2;
    private const long MaxSponsor = 100000;
    private const long StartSponsor = 10;

    public static string TabName(DealTab tab) => tab switch
    {
        DealTab.Bounties => "Награды",
        DealTab.Lessons => "Уроки и вести",
        DealTab.Caravans => "Караваны",
        DealTab.Loans => "Займы",
        _ => "Биржа",
    };

    // A tab exists only while its deals are on.
    public static bool Enabled(DealTab tab, SimulationRules rules) => tab switch
    {
        DealTab.Bounties => rules.BountiesEnabled,
        DealTab.Lessons => rules.KnowledgeTradeEnabled,
        DealTab.Caravans => rules.CaravansEnabled,
        DealTab.Loans => rules.LoansEnabled,
        _ => false,
    };

    // A lesson under way and bought news are the viewer's by their kind.
    public static bool IsOwn(in DealRow row)
        => (row.Flags & DealFlags.Own) != 0 || row.Kind == DealRowKind.Lesson || row.Kind == DealRowKind.NewsSale;

    // The same row across two packets.
    public static bool Same(in DealRow a, in DealRow b)
        => a.Kind == b.Kind && a.Id == b.Id && a.Party == b.Party && a.Subject == b.Subject && a.Aux == b.Aux;

    public static string Empty(bool own) => own ? "У вас нет сделок" : "Нет открытых сделок";

    public static string Title(in DealRow row) => row.Kind switch
    {
        DealRowKind.Bounty => $"Колония {row.Party} · {Task(row.Subject)}, {Number(row.Value)} за ед. энергии",
        DealRowKind.LessonOffer => $"Навык {row.Subject} · {Who(row.Party)}, {row.Amount}",
        DealRowKind.Lesson => $"Урок по навыку {row.Subject} · {Who(row.Party)}",
        DealRowKind.NewsOffer => $"{Claim(row.Subject)} · {Who(row.Party)}, {row.Amount}",
        DealRowKind.NewsSale => $"{Claim(row.Subject)} в ({Number(row.X)}; {Number(row.Z)})",
        DealRowKind.Caravan => $"Колония {row.Party} → {row.Aux} · {Cargo(row.Subject)} {Number(row.Value)}",
        DealRowKind.CaravanQuote => $"Колония {row.Party} продаёт {Cargo(row.Subject)} {Number(row.Value)}",
        DealRowKind.Loan => $"{Who(row.Party)} → колония {row.Aux} · долг {row.Amount}",
        DealRowKind.Borrower => $"Колония {row.Party} · риск {Percent(row.Score)}",
        _ => string.Empty,
    };

    // Price, risk and what returns when it fails.
    public static string Terms(in DealRow row) => row.Kind switch
    {
        DealRowKind.Bounty => $"За единицу доставленной энергии платят {Number(row.Value)}, осталось {row.Amount}.\n" +
            $"Через {Number(row.Seconds)} с остаток вернётся заказчику.",
        DealRowKind.LessonOffer => $"Цена {row.Amount}, до уровня {Number(row.Value)}.\nУроков дано {Number(row.Score)}.\n" +
            "Без практики уровень не растёт. При уходе любой стороны остаток вернётся ученику.",
        DealRowKind.Lesson => $"Цена {row.Amount}, до уровня {Number(row.Value)}, удержано {row.Back}.\n" +
            $"Через {Number(row.Seconds)} с остаток вернётся ученику.",
        DealRowKind.NewsOffer => $"Цена {row.Amount}. Доверие к продавцу {Percent(row.Score)}.\nСведения могут быть ложными или устаревшими.\n" +
            $"Вернутся {row.Back}, если никто из ваших не подтвердит сведения на месте.",
        DealRowKind.NewsSale => $"Доверие к продавцу {Percent(row.Score)}, удержано {row.Back}.\n" +
            $"Проверьте сведения на месте за {Number(row.Seconds)} с.",
        DealRowKind.Caravan => $"Охрана {Number(row.Score)}, фонд охраны {row.Amount}, удержано {row.Back}.\n" +
            "Продавец получит оплату за доставленное, остаток вернётся плательщику." +
            ((row.Flags & DealFlags.Returning) != 0 ? "\nКараван возвращается." : string.Empty),
        DealRowKind.CaravanQuote => $"Цена {row.Amount} за {Number(row.Value)}.\nВ пути возможны потери и набеги.\n" +
            "Деньги за пропавший груз вернутся вам.",
        DealRowKind.Loan => $"Долг {row.Amount}, вторая часть {row.Back}, ставка {Percent(row.Value)}.\n" +
            (row.Score > 0f ? "При просрочке платит вся казна." : $"Срок через {Number(row.Seconds)} с.") +
            "\nПри гибели колонии вернётся только то, что у неё осталось.",
        DealRowKind.Borrower => $"Ставка {Percent(row.Value)}, риск {Percent(row.Score)}.\n" +
            $"Погашено {row.Subject}, просрочено {row.Aux}.\n" +
            ((row.Flags & DealFlags.CanAct) != 0
                ? "Вторую часть выплатят только при росте колонии, иначе она вернётся.\nПри гибели колонии остаток долга пропадёт."
                : "Сейчас займы не нужны"),
        _ => string.Empty,
    };

    // What the viewer may confirm on a row, first the usual one.
    public static int Actions(in DealRow row, DealVerb[] actions)
    {
        bool own = (row.Flags & DealFlags.Own) != 0;
        bool can = (row.Flags & DealFlags.CanAct) != 0;
        int n = 0;
        switch (row.Kind)
        {
            case DealRowKind.Bounty when own: actions[n++] = DealVerb.CancelBounty; break;
            case DealRowKind.LessonOffer: actions[n++] = own ? DealVerb.WithdrawLesson : DealVerb.BuyLesson; break;
            case DealRowKind.NewsOffer when !own: actions[n++] = DealVerb.BuyNews; break;
            case DealRowKind.Caravan:
                actions[n++] = DealVerb.SponsorGuard;
                if (row.Subject == (int)CargoKind.Food) actions[n++] = DealVerb.RaidCaravan;
                break;
            case DealRowKind.CaravanQuote: actions[n++] = DealVerb.OrderCaravan; break;
            case DealRowKind.Borrower when can: actions[n++] = DealVerb.Lend; break;
        }
        return n;
    }

    public static string ActionName(DealVerb verb) => verb switch
    {
        DealVerb.CancelBounty => "Снять награду",
        DealVerb.WithdrawLesson => "Отозвать",
        DealVerb.BuyLesson => "Купить урок",
        DealVerb.BuyNews => "Купить весть",
        DealVerb.SponsorGuard => "Нанять охрану",
        DealVerb.RaidCaravan => "Набег",
        DealVerb.OrderCaravan => "Заказать караван",
        DealVerb.Lend => "Дать взаймы",
        _ => "Подтвердить",
    };

    // The one number a row asks for before it can be confirmed.
    public static bool TryChoice(in DealRow row, out string name, out long min, out long max, out long start)
    {
        switch (row.Kind)
        {
            case DealRowKind.Caravan:
                (name, min, max, start) = ("Монеты", 1, MaxSponsor, StartSponsor);
                return true;
            case DealRowKind.CaravanQuote:
                (name, min, max, start) = ("Покупатель", 0, ColonyRegistry.MaxColonies - 1, row.Party == 0 ? 1 : 0);
                return true;
            case DealRowKind.Borrower when (row.Flags & DealFlags.CanAct) != 0:
                (name, min, max, start) = ("Монеты", row.Back, row.Amount, row.Back);
                return true;
            default:
                (name, min, max, start) = (string.Empty, 0, 0, 0);
                return false;
        }
    }

    public static DealRequest Request(DealVerb verb, in DealRow row, long choice) => verb switch
    {
        DealVerb.CancelBounty => new DealRequest { Verb = verb, Target = row.Id },
        DealVerb.WithdrawLesson => new DealRequest { Verb = verb, Subject = row.Subject },
        DealVerb.BuyLesson => new DealRequest { Verb = verb, Target = row.Party, Subject = row.Subject },
        DealVerb.BuyNews => new DealRequest { Verb = verb, Target = row.Id },
        DealVerb.SponsorGuard => new DealRequest { Verb = verb, Target = row.Id, Amount = choice },
        DealVerb.RaidCaravan => new DealRequest { Verb = verb, Target = row.Id },
        DealVerb.OrderCaravan => new DealRequest
        {
            Verb = verb, Target = (int)choice, Amount = row.Party, Subject = row.Subject, Value = row.Value,
        },
        DealVerb.Lend => new DealRequest { Verb = verb, Target = row.Party, Amount = choice },
        _ => new DealRequest { Verb = DealVerb.Count },
    };

    public static string Answer(DealResult result) => result switch
    {
        DealResult.Ok => "Готово",
        DealResult.Closed => "Сделки отключены в этом мире",
        DealResult.Busy => "Слишком много запросов",
        DealResult.Dead => "Тело погибло",
        DealResult.BadRequest => "Недопустимые условия",
        DealResult.NoColony => "Колония не найдена",
        DealResult.NoMoney => "Не хватает денег",
        DealResult.Full => "Слишком много сделок",
        DealResult.NotFound => "Сделка не найдена",
        DealResult.NotYours => "Чужая сделка",
        DealResult.OwnDeal => "С собой торговать нельзя",
        DealResult.TooFar => "Слишком далеко",
        DealResult.NotEligible => "Условия не выполнены",
        DealResult.NoGoods => "Нечего передать",
        DealResult.AlreadyKnown => "Уже известно",
        DealResult.Sated => "Желудок полон",
        _ => "Сделки пока недоступны",
    };

    private static string Who(int account)
        => account == MoneyAccounts.Vault ? "казна"
            : CodexAuthor.IsColony(account) ? "колония " + CodexAuthor.ColonyOf(account)
            : CodexAuthor.IsPlayer(account) ? "игрок" : "существо " + account;

    private static string Task(int kind) => kind == (int)TaskKind.BringFuel ? "топливо" : "еда";
    private static string Cargo(int kind) => kind == (int)CargoKind.Stone ? "камень" : "еда";
    private static string Claim(int kind) => kind == (int)NewsKind.Danger ? "Опасное место" : "Место с едой";
    private static string Number(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    private static string Percent(float share) => Number(share * 100f) + "%";
}
