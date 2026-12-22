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
            netMoney.Value = economy.Accounts.BalanceOf(MoneyAccount);
        }

        private bool TryJoinEconomy()
        {
            if (!profileAuthenticated || profile == null || !ServiceLocator.Services.TryGet(out economy)) return false;
            if (!IsOwner) economy.Join(MoneyAccount, profile.Money, profile.MoneyRound);
            else
            {
                if (!ServiceLocator.Services.TryGet(out WorldRegistry registry) || !registry.HasLoadedWorld) return false;
                economy.JoinHost(MoneyAccount, registry.GetCurrentState().currency);
            }
            moneyJoined = true;
            return true;
        }

        private void CaptureMoney()
        {
            if (!moneyJoined) return;
            profile.Money = economy.Accounts.BalanceOf(MoneyAccount);
            profile.MoneyRound = economy.DecayRound;
        }

        private void LeaveEconomy()
        {
            if (!moneyJoined) return;
            moneyJoined = false;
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
