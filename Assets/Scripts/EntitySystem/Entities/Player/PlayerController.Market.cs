using System;
using UnityEngine;
using Unity.Mathematics;
using Unity.Netcode;

using TheRavine.Base;
using TheRavine.ObjectControl;
using TheRavine.Inventory;

namespace TheRavine.EntityControl
{
    // The player on the exchange. The client sends intent; goods and money move only on the server.
    public partial class PlayerController : ITradeParty
    {
        private RateBudget marketBudget;
        [SerializeField] private float marketRate = 2f, marketBurst = 4f, owedRetrySeconds = 1f;
        [SerializeField] private int marketBookDepth = 5;
        [SerializeField] private float marketViewSeconds = 0.5f;
        private int watchedGood = -1;
        private byte[] sentView;
        private double nextViewTime;
        private GoodsBag owed = new();
        private bool leavingMarket;
        private double nextOwedTime;

        public bool RequestMarketOrder(int objectId, OrderSide side, int quantity, long price)
        {
            if (!IsSpawned || !IsOwner || quantity < 1) return false;
            if (side == OrderSide.Sell)
            {
                ReadOnlySpan<int> ids = stackalloc int[] { objectId };
                ReadOnlySpan<int> counts = stackalloc int[] { quantity };
                if (!ReserveStock(ids, counts)) return false;
            }
            MarketOrderServerRpc(objectId, (byte)side, quantity, price);
            return true;
        }

        public bool RequestMarketCancel(int lotId)
        {
            if (!IsSpawned || !IsOwner) return false;
            MarketCancelServerRpc(lotId);
            return true;
        }

        // objectId below zero asks for the quotes of every good.
        public bool RequestMarketQuote(int objectId)
        {
            if (!IsSpawned || !IsOwner) return false;
            MarketQueryServerRpc(objectId);
            return true;
        }

        // The market panel names the good it shows; below zero it is closed.
        public bool RequestMarketWatch(int objectId)
        {
            if (!IsSpawned || !IsOwner) return false;
            MarketWatchServerRpc(objectId);
            return true;
        }

        private bool TryConsumeMarket()
        {
            if (marketBudget.TryConsume(Time.unscaledTimeAsDouble, marketRate, marketBurst)) return true;

            refusedEdits++;
            return false;
        }

        [ServerRpc]
        private void MarketOrderServerRpc(int objectId, byte side, int quantity, long price)
        {
            int lot = 0, filled = 0;
            MarketResult result = MarketResult.NotReady;
            if (ProfileAuthorityReady) result = TryConsumeMarket() ? TryMarketOrder(objectId, side, quantity, price, out lot, out filled) : MarketResult.Busy;

            // The owner reserved what it offered to sell; the answer releases it and names what left the inventory.
            int reserved = side == (byte)OrderSide.Sell ? math.max(quantity, 0) : 0;
            MarketResultClientRpc((byte)MarketAction.Order, objectId, reserved, PlayerMarket.Accepted(result) ? reserved : 0,
                (byte)result, lot, filled, OwnerTarget());
        }

        private MarketResult TryMarketOrder(int objectId, byte side, int quantity, long price, out int lot, out int filled)
        {
            lot = 0;
            filled = 0;
            if (playerEntity is not PlayerEntity player || player.IsDisposed || !player.IsActive.Value) return MarketResult.Dead;
            if ((!moneyJoined && !TryJoinEconomy()) || !ServiceLocator.Services.TryGet(out ObjectSystem objects) ||
                !ServiceLocator.Services.TryGet(out ColonyRegistry colonies))
                return MarketResult.NotReady;

            var rules = SimulationRules.Active;
            IInventoryItemInfo item = (uint)objectId <= ushort.MaxValue ? objects.GetInfo(objectId)?.InventoryItemInfo : null;
            Vector3 self = transform.position;
            PlayerBody body = player.Body;
            MarketResult check = PlayerMarket.CheckOrder(body != null && body.HasVitals, body != null && !body.IsDead,
                SiteServices.CanTradeAt(colonies, new float2(self.x, self.z), rules), item != null && rules.EconomyGoodIndex(objectId) >= 0,
                side, quantity, price, UsesLedger ? ledger.Count(item) : int.MaxValue, economy.Accounts.BalanceOf(MoneyAccount),
                !UsesLedger || side != (byte)OrderSide.Buy || ledger.CanCredit(item, quantity), rules);
            if (check != MarketResult.Resting) return check;

            return PlayerMarket.FromBook(economy.Exchange.Place(MoneyAccount, objectId, (OrderSide)side, quantity, price,
                SimulationClock.TimeD, out lot, out filled, SiteServices.FeeAt(colonies, new float2(self.x, self.z), rules)));
        }

        [ServerRpc]
        private void MarketCancelServerRpc(int lotId)
        {
            MarketResult result = MarketResult.NotReady;
            if (ProfileAuthorityReady) result = TryConsumeMarket() ? TryMarketCancel(lotId) : MarketResult.Busy;
            MarketResultClientRpc((byte)MarketAction.Cancel, 0, 0, 0, (byte)result, lotId, 0, OwnerTarget());
        }

        private MarketResult TryMarketCancel(int lotId)
        {
            if (playerEntity is not PlayerEntity player || player.IsDisposed || !player.IsActive.Value) return MarketResult.Dead;
            if (!moneyJoined || !ServiceLocator.Services.TryGet(out ColonyRegistry colonies)) return MarketResult.NotReady;

            Vector3 self = transform.position;
            PlayerBody body = player.Body;
            MarketResult check = PlayerMarket.CheckBody(body != null && body.HasVitals, body != null && !body.IsDead,
                SiteServices.CanTradeAt(colonies, new float2(self.x, self.z), SimulationRules.Active));
            if (check != MarketResult.Resting) return check;
            return economy.Exchange.Cancel(MoneyAccount, lotId) ? MarketResult.Cancelled : MarketResult.NoLot;
        }

        [ServerRpc]
        private void MarketQueryServerRpc(int objectId)
        {
            if (!ProfileAuthorityReady || !TryConsumeMarket() || (!moneyJoined && !TryJoinEconomy())) return;

            var rules = SimulationRules.Active;
            if (objectId < 0)
            {
                for (int i = 0; i < rules.EconomyGoodCount; i++) SendQuote(i, rules.GoodAt(i).objectId);
                return;
            }

            int index = rules.EconomyGoodIndex(objectId);
            if (index < 0) return;
            SendQuote(index, objectId);
            SendBook(objectId, OrderSide.Sell, MarketLineKind.Ask);
            SendBook(objectId, OrderSide.Buy, MarketLineKind.Bid);
        }

        private void SendQuote(int index, int objectId)
        {
            var book = economy.Exchange.Book;
            var asks = book.Side(objectId, OrderSide.Sell);
            var bids = book.Side(objectId, OrderSide.Buy);
            long bid = bids.Count > 0 ? book.At(bids[0]).Price : 0L;
            long ask = asks.Count > 0 ? book.At(asks[0]).Price : 0L;
            MarketLineClientRpc((byte)MarketLineKind.Quote, objectId, bid, ask, economy.Maker.Reference(index),
                economy.Maker.Stock.Of(objectId), 0, OwnerTarget());
        }

        // The best lots of a side, and every lot of the asker with its number.
        private void SendBook(int objectId, OrderSide side, MarketLineKind kind)
        {
            var book = economy.Exchange.Book;
            var lots = book.Side(objectId, side);
            for (int i = 0; i < lots.Count; i++)
            {
                BookLot lot = book.At(lots[i]);
                bool own = lot.Owner == MoneyAccount;
                if (i >= marketBookDepth && !own) continue;
                MarketLineClientRpc((byte)(own ? MarketLineKind.Own : kind), objectId, lot.Price, (long)side, 0L, lot.Quantity,
                    own ? lot.Id : 0, OwnerTarget());
            }
        }

        [ServerRpc]
        private void MarketWatchServerRpc(int objectId)
        {
            if (objectId >= 0 && (!ProfileAuthorityReady || !TryConsumeMarket() || SimulationRules.Active.EconomyGoodIndex(objectId) < 0)) return;
            watchedGood = math.max(objectId, -1);
            sentView = null;
            nextViewTime = 0d;
        }

        // Sent only while the panel is open and only when what it shows changed.
        private void TickMarketView()
        {
            if (watchedGood < 0 || Time.unscaledTimeAsDouble < nextViewTime || (!moneyJoined && !TryJoinEconomy())) return;
            nextViewTime = Time.unscaledTimeAsDouble + marketViewSeconds;

            var rules = SimulationRules.Active;
            float fee = ServiceLocator.Services.TryGet(out ColonyRegistry colonies)
                ? SiteServices.FeeAt(colonies, new float2(transform.position.x, transform.position.z), rules).Rate
                : rules.NestFee;
            var packet = MarketPacket.Build(economy, rules, MoneyAccount, watchedGood, TradeState(), fee);
            if (packet == null) return;
            byte[] data = packet.Encode();
            if (data.AsSpan().SequenceEqual(sentView)) return;
            sentView = data;
            MarketViewClientRpc(data, OwnerTarget());
        }

        // Resting while the body may trade where it stands, otherwise why not.
        private MarketResult TradeState()
        {
            if (playerEntity is not PlayerEntity player || player.IsDisposed || !player.IsActive.Value ||
                !ServiceLocator.Services.TryGet(out ColonyRegistry colonies))
                return MarketResult.NotReady;
            Vector3 self = transform.position;
            PlayerBody body = player.Body;
            return PlayerMarket.CheckBody(body != null && body.HasVitals, body != null && !body.IsDead,
                SiteServices.CanTradeAt(colonies, new float2(self.x, self.z), SimulationRules.Active));
        }

        [ClientRpc]
        private void MarketViewClientRpc(byte[] data, ClientRpcParams rpcParams = default)
        {
            if (IsOwner && MarketPacket.TryDecode(data, SimulationRules.Active, out MarketPacket packet))
                entityEventBus?.Invoke(playerEntity, new MarketViewEvent { Packet = packet });
        }

        [ClientRpc]
        private void MarketResultClientRpc(byte action, int objectId, int reserved, int taken, byte result, int lotId, int filled,
            ClientRpcParams rpcParams = default)
        {
            entityEventBus?.Invoke(playerEntity, new MarketResultEvent
            {
                Action = action, ObjectId = objectId, Reserved = reserved, Taken = taken, Result = result, LotId = lotId, Filled = filled,
            });
        }

        [ClientRpc]
        private void MarketGoodsClientRpc(int objectId, int amount, ClientRpcParams rpcParams = default)
        {
            if (!IsOwner || IsServer) return;
            entityEventBus?.Invoke(playerEntity, new MarketGoodsEvent { ObjectId = objectId, Amount = amount });
        }

        [ClientRpc]
        private void MarketLineClientRpc(byte kind, int objectId, long price, long other, long reference, int quantity, int lotId,
            ClientRpcParams rpcParams = default)
        {
            entityEventBus?.Invoke(playerEntity, new MarketLineEvent
            {
                Kind = kind, ObjectId = objectId, Price = price, Other = other, Reference = reference, Quantity = quantity, LotId = lotId,
            });
        }

        // The host has no item ledger: its stock was reserved by its inventory, which the result of the order empties.
        bool ITradeParty.TryEscrow(int good, int quantity)
            => !UsesLedger || (ServiceLocator.Services.TryGet(out ObjectSystem objects) &&
                ledger.TryDebit(objects.GetInfo(good)?.InventoryItemInfo, quantity));

        void ITradeParty.Receive(int good, int quantity)
        {
            owed.Add(good, quantity);
            DeliverOwed();
        }

        void ITradeParty.LotEnded(in BookLot lot, LotEnd end)
        {
            if (leavingMarket || end == LotEnd.Cancelled || !IsSpawned) return;
            MarketResult result = end == LotEnd.Filled ? MarketResult.Filled : MarketResult.Expired;
            MarketResultClientRpc((byte)MarketAction.Ended, lot.Good, 0, 0, (byte)result, lot.Id, 0, OwnerTarget());
        }

        // Goods the inventory has no room for stay owed and are offered again.
        private void DeliverOwed()
        {
            if (owed.Count == 0 || !ServiceLocator.Services.TryGet(out ObjectSystem objects)) return;
            IInventoryGrant grant = null;
            if (!UsesLedger && !ServiceLocator.Services.TryGet(out grant)) return;

            for (int i = owed.Count - 1; i >= 0; i--)
            {
                int good = owed.GoodAt(i), quantity = owed.CountAt(i);
                IInventoryItemInfo item = objects.GetInfo(good)?.InventoryItemInfo;
                if (item == null) continue;
                if (!UsesLedger)
                {
                    if (!grant.TryGrant(item, quantity)) continue;
                }
                else
                {
                    if (!ledger.CanCredit(item, quantity)) continue;
                    ledger.Credit(item, quantity);
                    if (!leavingMarket && IsSpawned) MarketGoodsClientRpc(good, quantity, OwnerTarget());
                }
                owed.RemoveAt(i);
            }
        }

        private void RetryOwed()
        {
            if (owed.Count == 0 || Time.unscaledTimeAsDouble < nextOwedTime) return;
            nextOwedTime = Time.unscaledTimeAsDouble + owedRetrySeconds;
            DeliverOwed();
        }

        // A restored profile is owed goods: they enter the ledger before the inventory is sent to the owner.
        private void RestoreOwed()
        {
            owed.Restore(profile.ReturnGoods, profile.ReturnCounts);
            if (owed.Count == 0 || !ServiceLocator.Services.TryGet(out ObjectSystem objects)) return;
            for (int i = owed.Count - 1; i >= 0; i--)
            {
                IInventoryItemInfo item = objects.GetInfo(owed.GoodAt(i))?.InventoryItemInfo;
                if (item == null || !ledger.CanCredit(item, owed.CountAt(i))) continue;
                ledger.Credit(item, owed.CountAt(i));
                owed.RemoveAt(i);
            }
            profile.Inventory = ledger.Capture();
            profile.HasInventoryLayout = ledger.HasLayout;
            // What entered the ledger is no longer owed, also when the economy is off and nothing else rewrites the list.
            owed.Capture(out profile.ReturnGoods, out profile.ReturnCounts);
        }

        // Death and disconnect: every open lot of the player is cancelled and what it held comes back.
        internal void CancelMarketLots()
        {
            if (IsServer && moneyJoined) economy.Exchange.CancelAll(MoneyAccount);
        }
    }
}
