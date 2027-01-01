using Unity.Mathematics;

namespace TheRavine.EntityControl
{
    public enum MarketResult : byte
    {
        Resting,
        Filled,
        Cancelled,
        Expired,
        NotReady,
        Busy,
        Dead,
        NotAtNest,
        BadGood,
        BadSide,
        BadQuantity,
        BadPrice,
        NoStock,
        NoMoney,
        NoRoom,
        TooManyLots,
        NoLot,
    }

    public enum MarketAction : byte { Order, Cancel, Ended }

    public enum MarketLineKind : byte { Quote, Bid, Ask, Own }

    // What the server requires of a market request. The price in it is the offer of the player, never a balance.
    public static class PlayerMarket
    {
        public static MarketResult CheckBody(bool present, bool alive, bool atNest)
        {
            if (!present) return MarketResult.NotReady;
            if (!alive) return MarketResult.Dead;
            return atNest ? MarketResult.Resting : MarketResult.NotAtNest;
        }

        // Resting means the order may go to the book. room: the inventory takes the goods of a buy.
        public static MarketResult CheckOrder(bool present, bool alive, bool atNest, bool tradable, byte side, int quantity, long price,
            int stock, long balance, bool room, SimulationRules rules)
        {
            MarketResult body = CheckBody(present, alive, atNest);
            if (body != MarketResult.Resting) return body;
            if (!tradable) return MarketResult.BadGood;
            if (side != (byte)OrderSide.Buy && side != (byte)OrderSide.Sell) return MarketResult.BadSide;
            if (quantity < 1 || quantity > rules.MaxOrderQuantity) return MarketResult.BadQuantity;
            if (price < 1 || price > rules.MaxOrderPrice) return MarketResult.BadPrice;
            if (side == (byte)OrderSide.Sell) return stock >= quantity ? MarketResult.Resting : MarketResult.NoStock;
            if (balance < price * quantity) return MarketResult.NoMoney;
            return room ? MarketResult.Resting : MarketResult.NoRoom;
        }

        // Trade happens at a nest: any civil colony's, the own one or not.
        public static bool AtCivilNest(ColonyRegistry colonies, float2 at)
        {
            if (colonies == null) return false;
            for (int i = 0; i < colonies.Count; i++)
                if (!colonies[i].IsWild && colonies[i].Nest.Contains(at)) return true;
            return false;
        }

        public static MarketResult FromBook(OrderResult result) => result switch
        {
            OrderResult.Resting => MarketResult.Resting,
            OrderResult.Filled => MarketResult.Filled,
            OrderResult.BadGood => MarketResult.BadGood,
            OrderResult.BadPrice => MarketResult.BadPrice,
            OrderResult.BadQuantity => MarketResult.BadQuantity,
            OrderResult.NoMoney => MarketResult.NoMoney,
            OrderResult.NoStock => MarketResult.NoStock,
            OrderResult.TooManyLots => MarketResult.TooManyLots,
            _ => MarketResult.NotReady,
        };

        public static bool Accepted(MarketResult result) => result == MarketResult.Resting || result == MarketResult.Filled;
    }
}
