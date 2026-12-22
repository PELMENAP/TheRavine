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
            if (verb == "list" && args.Length == 2) sent = player.RequestDealView((int)Tab, false);
            else if (TryRequest(verb, args, out DealRequest request)) sent = player.RequestDeal(in request);
            else
            {
                context.Display(Usage);
                return UniTask.CompletedTask;
            }
            if (!sent) context.Display("Запрос не отправлен");
            return UniTask.CompletedTask;
        }

        protected abstract bool TryRequest(string verb, string[] args, out DealRequest request);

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
            => _context.Display(DealView.Answer((DealVerb)e.Verb, (DealResult)e.Result, e.Id, e.Amount));

        private static void OnView(AEntity entity, DealViewEvent e)
        {
            DealPacket packet = e.Packet;
            if (packet.Count == 0) _context.Display(DealView.Empty(packet.Tab));
            for (int i = 0; i < packet.Count; i++) _context.Display(DealView.Row(in packet.Rows[i]));
        }
    }

    public sealed class BountyCommand : DealCommand
    {
        public override string Name => "~bounty";
        public override string ShortName => "~bn";
        public override string Description => "Баунти: ~bounty list | fund <колония> <food|fuel> <ставка> <сумма> [секунды] | cancel <номер>";
        protected override string Usage => "Использование: " + Description;
        protected override DealTab Tab => DealTab.Bounties;

        protected override bool TryRequest(string verb, string[] args, out DealRequest request)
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
}
