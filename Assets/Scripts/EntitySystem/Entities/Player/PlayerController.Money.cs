using System;
using Unity.Netcode;

using TheRavine.Base;

namespace TheRavine.EntityControl
{
    // The account of this player in the world economy: the server owns the balance, the owner only reads a copy.
    public partial class PlayerController
    {
        private readonly NetworkVariable<long> netMoney = new(-1L, NetworkVariableReadPermission.Owner, NetworkVariableWritePermission.Server);
        private WorldEconomy economy;
        private bool moneyJoined;
        private long mirroredMoney = -1L;

        private int MoneyAccount => CodexAuthor.ForPlayer(OwnerClientId);

        private void PublishMoney()
        {
            if (!moneyJoined && !TryJoinEconomy()) return;
            RetryOwed();
            TickMarketView();
            TickDealView();
            skillGraph?.LearnFrom(economy.Lessons, MoneyAccount);
            netMoney.Value = economy.Accounts.BalanceOf(MoneyAccount);
        }

        private bool TryJoinEconomy()
        {
            if (!profileAuthenticated || profile == null || !ServiceLocator.Services.TryGet(out economy)) return false;
            string key = profile.Id.ToString("N");
            if (!IsOwner) economy.Join(MoneyAccount, profile.Money, profile.MoneyRound, key);
            else
            {
                if (!ServiceLocator.Services.TryGet(out WorldRegistry registry) || !registry.HasLoadedWorld) return false;
                economy.JoinHost(MoneyAccount, registry.GetCurrentState().currency, key);
                owed = economy.HostReturns;
            }
            moneyJoined = true;
            leavingMarket = false;
            economy.Exchange.Attach(MoneyAccount, this);
            return true;
        }

        // The profile is written as if the open lots were cancelled.
        private void CaptureMoney()
        {
            if (!moneyJoined) return;
            profile.Money = economy.Holdings(MoneyAccount);
            profile.MoneyRound = economy.DecayRound;
            if (IsOwner) return;

            var held = new GoodsBag();
            owed.CopyTo(held);
            economy.Exchange.EscrowedGoods(MoneyAccount, held);
            held.Capture(out profile.ReturnGoods, out profile.ReturnCounts);
        }

        // Cancels the lots while the player can still take back what they hold; called before the profile is saved.
        private void CloseMarket()
        {
            if (!moneyJoined) return;
            leavingMarket = true;
            economy.Exchange.Detach(MoneyAccount);
            economy.CloseDeals(MoneyAccount);
        }

        private void LeaveEconomy()
        {
            if (!moneyJoined) return;
            moneyJoined = false;
            watchedGood = -1;
            watchedTab = -1;
            economy.CloseDeals(MoneyAccount);
            if (IsOwner && ServiceLocator.Services.TryGet(out WorldRegistry registry) && registry.HasLoadedWorld)
            {
                long balance = economy.Accounts.BalanceOf(MoneyAccount);
                registry.UpdateState(state => state.currency = (int)Math.Min(balance, int.MaxValue));
            }
            economy.Leave(MoneyAccount);
        }

        private void MirrorMoney()
        {
            long money = netMoney.Value;
            if (money < 0 || money == mirroredMoney || playerEntity is not PlayerEntity player) return;
            mirroredMoney = money;
            player.MirrorMoney(money);
        }
    }
}
