using System;
using System.Globalization;
using Cysharp.Threading.Tasks;

using TheRavine.EntityControl;
using TheRavine.Events;
using TheRavine.ObjectControl;

namespace TheRavine.Base
{
    // The player's side of the exchange in the terminal: requests go to the server, its answers are printed when they arrive.
    public class MarketCommand : ICommand
    {
        private const string Usage = "Использование: ~market status | settlements | list | book <товар> | buy <товар> <кол-во> <цена> | sell <товар> <кол-во> <цена> | cancel <номер>";

        private EventBus _bus;
        private CommandContext _context;

        public string Name => "~market";
        public string ShortName => "~mk";
        public string Description => "Рынок: ~market status | settlements | list | book <товар> | buy | sell <товар> <кол-во> <цена> | cancel <номер>";

        public UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            if (args.Length == 2 && args[1].Equals("settlements", StringComparison.OrdinalIgnoreCase))
            {
                if (!DebugCommandGate.TryEnter(context)) return UniTask.CompletedTask;
                var manager = UnityEngine.Object.FindAnyObjectByType<EntityManager>();
                if (manager == null || manager.Colonies == null) context.Display("Симуляция не готова");
                else
                {
                    context.Display(manager.SettlementStatus());
                    for (int i = 0; i < manager.Colonies.Count; i++)
                        if (!manager.Colonies[i].IsWild) context.Display(manager.SettlementDetail(manager.Colonies[i]));
                }
                return UniTask.CompletedTask;
            }
            if (!TryGetLocalPlayer(out PlayerEntity player))
            {
                context.Display("Игрок ещё не готов");
                return UniTask.CompletedTask;
            }
            if (!SimulationRules.Active.EconomyEnabled)
            {
                context.Display("Экономика в этом мире выключена");
                return UniTask.CompletedTask;
            }
            if (args.Length == 2 && args[1].Equals("status", StringComparison.OrdinalIgnoreCase))
            {
                if (WorldAuthority.IsAuthority && ServiceLocator.Services.TryGet(out WorldEconomy economy))
                    Status(context, economy);
                else context.Display(Loc.Get("market.status.server"));
                return UniTask.CompletedTask;
            }
            Listen(player, context);

            string verb = args.Length > 1 ? args[1].ToLowerInvariant() : string.Empty;
            bool sent;
            switch (verb)
            {
                case "list" when args.Length == 2:
                    sent = player.RequestMarketQuote(-1);
                    break;
                case "book" when args.Length == 3 && TryParseGood(args[2], out int shown):
                    sent = player.RequestMarketQuote(shown);
                    break;
                case "buy" or "sell" when args.Length == 5 && TryParseGood(args[2], out int good) &&
                    TryParse(args[3], out long quantity) && quantity is > 0 and <= int.MaxValue && TryParse(args[4], out long price):
                    sent = player.RequestMarketOrder(good, verb == "buy" ? OrderSide.Buy : OrderSide.Sell, (int)quantity, price);
                    break;
                case "cancel" when args.Length == 3 && TryParse(args[2], out long lot) && lot is > 0 and <= int.MaxValue:
                    sent = player.RequestMarketCancel((int)lot);
                    break;
                default:
                    context.Display(Usage);
                    return UniTask.CompletedTask;
            }
            if (!sent) context.Display("Запрос не отправлен: проверь запас в инвентаре");
            return UniTask.CompletedTask;
        }

        private static readonly string[] Labels =
        {
            "market.status.0", "market.status.1", "market.status.2", "market.status.3",
            "market.status.4", "market.status.5", "market.status.6", "market.status.7", "market.status.8",
            "market.status.9", "market.status.10", "market.status.11"
        };

        private static void Status(CommandContext context, WorldEconomy economy)
        {
            var a = economy.Activity;
            context.Display(Loc.Format("market.status.summary", a.Seconds, a.Count, a.Window, a.Goods,
                a.WarmFills, a.WarmVolume, economy.Caravans.Count));
            context.Display(Loc.Format("market.status.basis", SimulationRules.Active.ReserveDaySeconds));
            string Percent(double value) => double.IsNaN(value) ? "—" : value.ToString("+0.0%;-0.0%;0%");
            for (int i = 0; i < Labels.Length; i++)
            {
                var m = (MarketActivity.Metric)i;
                double n = a.Read(m);
                context.Display($"{Loc.Get(Labels[i])} — {(n < 0 ? "—" : n.ToString("0.##"))}  {Percent(a.Change(m, 1))} → {Percent(a.Change(m))}");
            }
            var phase = a.Diagnose();
            if (phase == MarketActivity.Phase.Unknown) context.Display(Loc.Format("market.status.short", a.Required));
            else
            {
                context.Display(Loc.Format("market.status.threshold", SimulationRules.Active.CycleChange));
                if (phase == MarketActivity.Phase.Stable) context.Display(Loc.Get("market.status.stable"));
                if (phase.HasFlag(MarketActivity.Phase.Boom)) context.Display(Loc.Get("market.status.boom"));
                if (phase.HasFlag(MarketActivity.Phase.Cooling)) context.Display(Loc.Get("market.status.cool"));
                if (phase.HasFlag(MarketActivity.Phase.Recession)) context.Display(Loc.Get("market.status.recession"));
                if (phase.HasFlag(MarketActivity.Phase.Inflation)) context.Display(Loc.Get("market.status.up"));
                if (phase.HasFlag(MarketActivity.Phase.Deflation)) context.Display(Loc.Get("market.status.down"));
                if (phase.HasFlag(MarketActivity.Phase.DebtStress)) context.Display(Loc.Format("market.status.debt", SimulationRules.Active.DebtStressRatio));
            }
            for (int i = 0; i < a.Goods; i++)
            {
                int id = SimulationRules.Active.GoodAt(i).objectId;
                long bid = 0, ask = long.MaxValue;
                var book = economy.Exchange.Book;
                for (int n = 0; n < book.SlotCount; n++)
                {
                    ref var lot = ref book.At(n);
                    if (lot.Quantity <= 0 || lot.Good != id) continue;
                    if (lot.Side == OrderSide.Buy) bid = Math.Max(bid, lot.Price);
                    else ask = Math.Min(ask, lot.Price);
                }
                if (bid > 0 && ask < long.MaxValue) context.Display(Loc.Format("market.status.spread", GoodName(id), ask - bid));
            }
            for (int i = 0; i < economy.Colonies.Count; i++)
            {
                var c = economy.Colonies[i];
                if (!c.IsWild && c.MemberCount > 0 && (c.UnmetFood > 0 || c.UnmetFuel > 0))
                    context.Display(Loc.Format("market.status.lack", c.ColonyId, c.UnmetFood, c.UnmetFuel));
            }
        }

        private static bool TryGetLocalPlayer(out PlayerEntity player)
        {
            player = null;
            if (WorldAuthority.TryGetLocalClientId(out ulong id) && ServiceLocator.Players.TryGetPlayerById(id, out AEntity entity))
                player = entity as PlayerEntity;
            return player != null && !player.IsDisposed;
        }

        private void Listen(PlayerEntity player, CommandContext context)
        {
            _context = context;
            EventBus bus = player.GetEntityComponent<EventBusComponent>().EventBus;
            if (ReferenceEquals(bus, _bus)) return;
            _bus?.Unsubscribe<MarketResultEvent>(OnResult);
            _bus?.Unsubscribe<MarketLineEvent>(OnLine);
            _bus = bus;
            _bus.Subscribe<MarketResultEvent>(OnResult);
            _bus.Subscribe<MarketLineEvent>(OnLine);
        }

        private void OnResult(AEntity entity, MarketResultEvent e)
        {
            var result = (MarketResult)e.Result;
            string lot = e.LotId > 0 ? $" #{e.LotId}" : string.Empty;
            switch ((MarketAction)e.Action)
            {
                case MarketAction.Order:
                    _context.Display(PlayerMarket.Accepted(result)
                        ? $"Заявка{lot} на {GoodName(e.ObjectId)}: {Message(result)}, исполнено {e.Filled}"
                        : $"Заявка отклонена: {Message(result)}");
                    break;
                case MarketAction.Cancel:
                    _context.Display($"Отмена{lot}: {Message(result)}");
                    break;
                default:
                    _context.Display($"Заявка{lot} на {GoodName(e.ObjectId)}: {Message(result)}");
                    break;
            }
        }

        private void OnLine(AEntity entity, MarketLineEvent e)
        {
            switch ((MarketLineKind)e.Kind)
            {
                case MarketLineKind.Quote:
                    _context.Display($"{GoodName(e.ObjectId)} [{e.ObjectId}]: покупка {Price(e.Price)}, продажа {Price(e.Other)}, " +
                        $"ориентир {Price(e.Reference)}, запас скупщика {e.Quantity}");
                    break;
                case MarketLineKind.Own:
                    _context.Display($"  моя #{e.LotId}: {Side((OrderSide)e.Other)} {e.Quantity} по {e.Price}");
                    break;
                default:
                    _context.Display($"  {Side((OrderSide)e.Other)} {e.Quantity} по {e.Price}");
                    break;
            }
        }

        private static string Price(long price) => price > 0 ? price.ToString(CultureInfo.InvariantCulture) : "—";
        private static string Side(OrderSide side) => side == OrderSide.Buy ? "покупают" : "продают";

        private static string Message(MarketResult result) => result switch
        {
            MarketResult.Resting => "в стакане",
            MarketResult.Filled => "исполнена",
            MarketResult.Cancelled => "отменена",
            MarketResult.Expired => "срок вышел",
            MarketResult.Busy => "слишком частые запросы",
            MarketResult.Dead => "тело мертво",
            MarketResult.NotAtNest => "торговать можно только внутри гнезда колонии",
            MarketResult.BadGood => "этот товар не торгуется",
            MarketResult.BadQuantity => "недопустимое количество",
            MarketResult.BadPrice => "недопустимая цена",
            MarketResult.NoStock => "не хватает товара",
            MarketResult.NoMoney => "не хватает денег",
            MarketResult.NoRoom => "нет места в инвентаре",
            MarketResult.TooManyLots => "слишком много открытых заявок на этот товар",
            MarketResult.NoLot => "нет такой заявки",
            _ => "рынок недоступен",
        };

        private static string GoodName(int objectId)
        {
            var item = ServiceLocator.Services.TryGet(out ObjectSystem objects) ? objects.GetInfo(objectId)?.InventoryItemInfo : null;
            return item != null ? item.id : objectId.ToString(CultureInfo.InvariantCulture);
        }

        // A good is named by its item id or its object id.
        private static bool TryParseGood(string token, out int objectId)
        {
            var rules = SimulationRules.Active;
            bool number = int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out int typed);
            for (int i = 0; i < rules.EconomyGoodCount; i++)
            {
                objectId = rules.GoodAt(i).objectId;
                if (number ? typed == objectId : string.Equals(GoodName(objectId), token, StringComparison.OrdinalIgnoreCase)) return true;
            }
            objectId = -1;
            return false;
        }

        private static bool TryParse(string token, out long value)
            => long.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}
