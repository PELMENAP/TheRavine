using System;
using System.Globalization;
using Cysharp.Threading.Tasks;

using TheRavine.EntityControl;
using TheRavine.Events;

namespace TheRavine.Base
{
    // The player's side of a deal in the terminal: requests go to the server, its answers are printed when they arrive.
    public abstract class DealCommand : ICommand
    {
        // One listener for every deal command, so that an answer is printed once.
        private static EventBus _bus;
        private static CommandContext _context;
        // The command whose list was asked for last: one tab may serve two commands.
        private static DealCommand _listed;
        // Answers the terminal waits for; the panel's own requests are not printed.
        private static int _requests;
        private static bool _listing;

        public abstract string Name { get; }
        public abstract string ShortName { get; }
        public abstract string Description { get; }
        protected abstract string Usage { get; }
        protected abstract DealTab Tab { get; }

        public UniTask ExecuteAsync(string[] args, CommandContext context)
        {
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
            Listen(player, context);

            string verb = args.Length > 1 ? args[1].ToLowerInvariant() : string.Empty;
            bool sent;
            if (verb == "list" && args.Length == 2)
            {
                _listed = this;
                _listing = sent = player.RequestDealView((int)Tab, false);
            }
            else if (TryRequest(player, verb, args, out DealRequest request))
            {
                sent = player.RequestDeal(in request);
                if (sent) _requests++;
            }
            else
            {
                context.Display(Usage);
                return UniTask.CompletedTask;
            }
            if (!sent) context.Display("Запрос не отправлен");
            return UniTask.CompletedTask;
        }

        protected abstract bool TryRequest(PlayerEntity player, string verb, string[] args, out DealRequest request);
        protected virtual bool Shows(DealRowKind kind) => true;

        protected static bool TryParse(string token, out long value)
            => long.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out value);

        protected static bool TryParseId(string token, out int id)
            => int.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out id);

        protected static bool TryParseNumber(string token, out float value)
            => float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);

        private static bool TryGetLocalPlayer(out PlayerEntity player)
        {
            player = null;
            if (WorldAuthority.TryGetLocalClientId(out ulong id) && ServiceLocator.Players.TryGetPlayerById(id, out AEntity entity))
                player = entity as PlayerEntity;
            return player != null && !player.IsDisposed;
        }

        private static void Listen(PlayerEntity player, CommandContext context)
        {
            _context = context;
            EventBus bus = player.GetEntityComponent<EventBusComponent>().EventBus;
            if (ReferenceEquals(bus, _bus)) return;
            _bus?.Unsubscribe<DealResultEvent>(OnResult);
            _bus?.Unsubscribe<DealViewEvent>(OnView);
            _bus = bus;
            _bus.Subscribe<DealResultEvent>(OnResult);
            _bus.Subscribe<DealViewEvent>(OnView);
        }

        private static void OnResult(AEntity entity, DealResultEvent e)
        {
            if (_requests <= 0) return;
            _requests--;
            _context.Display(DealView.Answer((DealVerb)e.Verb, (DealResult)e.Result, e.Id, e.Amount));
        }

        private static void OnView(AEntity entity, DealViewEvent e)
        {
            DealPacket packet = e.Packet;
            if (!_listing || _listed == null || packet.Tab != _listed.Tab) return;
            _listing = false;
            int shown = 0;
            for (int i = 0; i < packet.Count; i++)
            {
                if (!_listed.Shows(packet.Rows[i].Kind)) continue;
                _context.Display(DealView.Row(in packet.Rows[i]));
                shown++;
            }
            if (shown == 0) _context.Display(DealView.Empty(packet.Tab));
        }
    }

    public sealed class BountyCommand : DealCommand
    {
        public override string Name => "~bounty";
        public override string ShortName => "~bn";
        public override string Description => "Баунти: ~bounty list | fund <колония> <food|fuel> <ставка> <сумма> [секунды] | cancel <номер>";
        protected override string Usage => "Использование: " + Description;
        protected override DealTab Tab => DealTab.Bounties;

        protected override bool TryRequest(PlayerEntity player, string verb, string[] args, out DealRequest request)
        {
            request = default;
            if (verb == "cancel" && args.Length == 3 && TryParseId(args[2], out int bounty))
            {
                request = new DealRequest { Verb = DealVerb.CancelBounty, Target = bounty };
                return true;
            }
            if (verb != "fund" || args.Length is < 6 or > 7 || !TryParseId(args[2], out int colony) || !TryParseTask(args[3], out TaskKind kind) ||
                !TryParseNumber(args[4], out float rate) || !TryParse(args[5], out long total)) return false;

            float seconds = SimulationRules.Active.BountyMaxSeconds;
            if (args.Length == 7 && !TryParseNumber(args[6], out seconds)) return false;
            request = new DealRequest
            {
                Verb = DealVerb.FundBounty, Target = colony, Subject = (int)kind, Value = rate, Amount = total, Seconds = seconds,
            };
            return true;
        }

        private static bool TryParseTask(string token, out TaskKind kind)
        {
            kind = string.Equals(token, "food", StringComparison.OrdinalIgnoreCase) ? TaskKind.BringFood
                : string.Equals(token, "fuel", StringComparison.OrdinalIgnoreCase) ? TaskKind.BringFuel : TaskKind.None;
            return kind != TaskKind.None;
        }
    }

    public sealed class LessonCommand : DealCommand
    {
        public override string Name => "~lesson";
        public override string ShortName => "~ls";
        public override string Description => "Уроки: ~lesson offer <умение> <цена> | withdraw <умение> | list | buy <учитель> <умение>";
        protected override string Usage => "Использование: " + Description;
        protected override DealTab Tab => DealTab.Lessons;
        protected override bool Shows(DealRowKind kind) => kind is DealRowKind.Lesson or DealRowKind.LessonOffer;

        protected override bool TryRequest(PlayerEntity player, string verb, string[] args, out DealRequest request)
        {
            request = default;
            switch (verb)
            {
                case "offer" when args.Length == 4 && TryParseId(args[2], out int offered) && TryParse(args[3], out long price):
                    request = new DealRequest { Verb = DealVerb.OfferLesson, Subject = offered, Amount = price };
                    return true;
                case "withdraw" when args.Length == 3 && TryParseId(args[2], out int withdrawn):
                    request = new DealRequest { Verb = DealVerb.WithdrawLesson, Subject = withdrawn };
                    return true;
                case "buy" when args.Length == 4 && TryParseId(args[2], out int teacher) && TryParseId(args[3], out int skill):
                    request = new DealRequest { Verb = DealVerb.BuyLesson, Target = teacher, Subject = skill };
                    return true;
                default:
                    return false;
            }
        }
    }

    public sealed class NewsCommand : DealCommand
    {
        public override string Name => "~news";
        public override string ShortName => "~nw";
        public override string Description => "Новости: ~news sell food|danger <цена> [x z] | buy <номер> | list";
        protected override string Usage => "Использование: " + Description;
        protected override DealTab Tab => DealTab.Lessons;
        protected override bool Shows(DealRowKind kind) => kind is DealRowKind.NewsOffer or DealRowKind.NewsSale;

        protected override bool TryRequest(PlayerEntity player, string verb, string[] args, out DealRequest request)
        {
            request = default;
            if (verb == "buy" && args.Length == 3 && TryParseId(args[2], out int offer))
            {
                request = new DealRequest { Verb = DealVerb.BuyNews, Target = offer };
                return true;
            }
            if (verb != "sell" || args.Length is not (4 or 6) || !TryParse(args[3], out long price)) return false;

            NewsKind kind;
            if (string.Equals(args[2], "food", StringComparison.OrdinalIgnoreCase)) kind = NewsKind.Food;
            else if (string.Equals(args[2], "danger", StringComparison.OrdinalIgnoreCase)) kind = NewsKind.Danger;
            else return false;

            // Without coordinates the claim is about the place the player stands on.
            float x, z;
            if (args.Length == 6)
            {
                if (!TryParseNumber(args[4], out x) || !TryParseNumber(args[5], out z)) return false;
            }
            else
            {
                var at = player.GetEntityComponent<TransformComponent>().GetEntityPosition();
                x = at.x;
                z = at.z;
            }
            request = new DealRequest { Verb = DealVerb.SellNews, Subject = (int)kind, Amount = price, X = x, Z = z };
            return true;
        }
    }

    public sealed class CaravanCommand : DealCommand
    {
        public override string Name => "~caravan";
        public override string ShortName => "~cv";
        public override string Description =>
            "Караваны: ~caravan list | order <покупатель> <продавец> <food|stone> <объём> | sponsor <номер> <монеты> | raid [номер]";
        protected override string Usage => "Использование: " + Description;
        protected override DealTab Tab => DealTab.Caravans;

        protected override bool TryRequest(PlayerEntity player, string verb, string[] args, out DealRequest request)
        {
            request = default;
            int caravan = 0;
            if (verb == "raid" && (args.Length == 2 || (args.Length == 3 && TryParseId(args[2], out caravan))))
            {
                request = new DealRequest { Verb = DealVerb.RaidCaravan, Target = caravan };
                return true;
            }
            if (verb == "sponsor" && args.Length == 4 && TryParseId(args[2], out caravan) && TryParse(args[3], out long coins))
            {
                request = new DealRequest { Verb = DealVerb.SponsorGuard, Target = caravan, Amount = coins };
                return true;
            }
            if (verb != "order" || args.Length != 6 || !TryParseId(args[2], out int buyer) || !TryParseId(args[3], out int seller) ||
                !TryParseNumber(args[5], out float amount)) return false;

            CargoKind kind;
            if (string.Equals(args[4], "food", StringComparison.OrdinalIgnoreCase)) kind = CargoKind.Food;
            else if (string.Equals(args[4], "stone", StringComparison.OrdinalIgnoreCase)) kind = CargoKind.Stone;
            else return false;
            request = new DealRequest { Verb = DealVerb.OrderCaravan, Target = buyer, Amount = seller, Subject = (int)kind, Value = amount };
            return true;
        }
    }

    public sealed class LoanCommand : DealCommand
    {
        public override string Name => "~loan";
        public override string ShortName => "~ln";
        public override string Description => "Кредиты: ~loan list | lend <колония> <монеты>";
        protected override string Usage => "Использование: " + Description;
        protected override DealTab Tab => DealTab.Loans;

        protected override bool TryRequest(PlayerEntity player, string verb, string[] args, out DealRequest request)
        {
            request = default;
            if (verb != "lend" || args.Length != 4 || !TryParseId(args[2], out int colony) || !TryParse(args[3], out long coins)) return false;
            request = new DealRequest { Verb = DealVerb.Lend, Target = colony, Amount = coins };
            return true;
        }
    }
}
