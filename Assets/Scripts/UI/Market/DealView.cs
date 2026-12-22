using System.Globalization;

// The words of the deals: the same ones the terminal prints and the panel shows.
public static class DealView
{
    public static string Result(DealResult result) => result switch
    {
        DealResult.Ok => "принято",
        DealResult.Closed => "такие сделки в этом мире выключены",
        DealResult.Busy => "слишком частые запросы",
        DealResult.Dead => "тело мертво",
        DealResult.BadRequest => "недопустимые условия",
        DealResult.NoColony => "нет такой колонии",
        DealResult.NoMoney => "не хватает денег",
        DealResult.Full => "слишком много открытых сделок",
        DealResult.NotFound => "нет такой сделки",
        DealResult.NotYours => "это чужая сделка",
        DealResult.OwnDeal => "нельзя заключить сделку с собой",
        DealResult.TooFar => "слишком далеко",
        DealResult.NotEligible => "условия не выполнены",
        DealResult.NoGoods => "нечего передать",
        DealResult.AlreadyKnown => "это уже известно",
        DealResult.Sated => "желудок полон",
        _ => "сделки недоступны",
    };

    public static string Verb(DealVerb verb) => verb switch
    {
        DealVerb.FundBounty => "Баунти",
        DealVerb.CancelBounty => "Отмена баунти",
        DealVerb.OfferLesson => "Предложение урока",
        DealVerb.WithdrawLesson => "Снятие урока",
        DealVerb.BuyLesson => "Урок",
        DealVerb.SellNews => "Продажа новости",
        DealVerb.BuyNews => "Покупка новости",
        DealVerb.OrderCaravan => "Караван",
        DealVerb.SponsorGuard => "Взнос на охрану",
        DealVerb.RaidCaravan => "Налёт на караван",
        DealVerb.Lend => "Кредит",
        _ => "Сделка",
    };

    public static string Answer(DealVerb verb, DealResult result, int id, long amount)
    {
        string number = id > 0 ? $" #{id}" : string.Empty;
        string money = result == DealResult.Ok && amount > 0 ? $", {amount} монет" : string.Empty;
        return $"{Verb(verb)}{number}: {Result(result)}{money}";
    }

    public static string Task(TaskKind kind) => kind == TaskKind.BringFuel ? "топливо" : "еда";

    public static string Number(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    // One line: what is offered, the terms and what returns when it fails.
    public static string Row(in DealRow row) => row.Kind switch
    {
        DealRowKind.Bounty => $"#{row.Id} колония {row.Party}: {Task((TaskKind)row.Subject)}, {Number(row.Value)} за единицу энергии, " +
            $"осталось {row.Amount}, {Number(row.Seconds)} с; остаток вернётся заказчику{Own(row)}",
        DealRowKind.LessonOffer => $"учитель {row.Party}: умение {row.Subject} до уровня {Number(row.Value)}, {row.Amount} монет" +
            (row.Score > 0f ? $", проведено уроков {Number(row.Score)}" : string.Empty) +
            $"; неотработанное вернётся ученику{Own(row)}",
        DealRowKind.Lesson => $"урок #{row.Id} с {row.Party}: умение {row.Subject} до уровня {Number(row.Value)}, {row.Amount} монет, " +
            $"вернётся {row.Back}, {Number(row.Seconds)} с",
        DealRowKind.NewsOffer => $"#{row.Id} продавец {row.Party} (доверие {Number(row.Score)}): {Claim((NewsKind)row.Subject)}, {row.Amount} монет; " +
            $"{row.Back} вернётся, если не подтвердится{Own(row)}",
        DealRowKind.NewsSale => $"куплено #{row.Id}: {Claim((NewsKind)row.Subject)} в ({Number(row.X)}; {Number(row.Z)}), " +
            $"доверие {Number(row.Score)}, в залоге {row.Back}, {Number(row.Seconds)} с",
        DealRowKind.Caravan => $"караван #{row.Id} {row.Party} → {row.Aux}: {Cargo((CargoKind)row.Subject)} {Number(row.Value)}, " +
            $"охраны {Number(row.Score)}, на охрану {row.Amount} монет, в залоге {row.Back}, ({Number(row.X)}; {Number(row.Z)})" +
            ((row.Flags & DealFlags.Returning) != 0 ? ", возвращается" : string.Empty) + Own(row),
        DealRowKind.CaravanQuote => $"колония {row.Party} продаёт: {Cargo((CargoKind)row.Subject)} до {Number(row.Value)} за {row.Amount} монет; " +
            "за недошедшее деньги вернутся",
        DealRowKind.Loan => $"кредит #{row.Id}: {Account(row.Party)} → колония {row.Aux}, долг {row.Amount}, ставка {Percent(row.Value)}, " +
            $"вторая часть {row.Back}, до срока {Number(row.Seconds)} с" + (row.Score > 0f ? ", просрочен" : string.Empty) +
            "; с гибелью колонии остаток долга пропадает" + Own(row),
        DealRowKind.Borrower => $"колония {row.Party}: риск {Percent(row.Score)}, ставка {Percent(row.Value)}, " +
            $"возвращено кредитов {row.Subject}, просрочено {row.Aux}" + ((row.Flags & DealFlags.CanAct) != 0
                ? $"; берёт {row.Back}–{row.Amount}: вторая часть после роста, иначе вернётся; с гибелью колонии долг пропадает"
                : "; сейчас не берёт"),
        _ => string.Empty,
    };

    public static string Account(int account)
        => account == MoneyAccounts.Vault ? "хранилище"
            : CodexAuthor.IsColony(account) ? $"колония {CodexAuthor.ColonyOf(account)}"
            : CodexAuthor.IsPlayer(account) ? "игрок" : $"существо {account}";

    public static string Percent(float share) => Number(share * 100f) + "%";

    public static string Cargo(CargoKind kind) => kind == CargoKind.Stone ? "камень" : "еда";

    public static string Claim(NewsKind kind) => kind == NewsKind.Danger ? "опасное место" : "место с едой";

    public static string Empty(DealTab tab) => tab switch
    {
        DealTab.Bounties => "Открытых баунти нет",
        DealTab.Lessons => "Уроков и новостей нет",
        DealTab.Caravans => "Караванов и излишков нет",
        DealTab.Loans => "Кредитов и заёмщиков нет",
        _ => "Пусто",
    };

    private static string Own(in DealRow row) => (row.Flags & DealFlags.Own) != 0 ? " (моя)" : string.Empty;
}
