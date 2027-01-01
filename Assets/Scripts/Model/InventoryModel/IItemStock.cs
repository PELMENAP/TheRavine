// What a body owns, read by quality: the ledger of a remote player on the server, the inventory of the host.
public interface IItemStock
{
    // The most flawed units of the item whose quality key is below the given one; -1 when there are none.
    int NextWorst(string itemId, int below, out int count);

    // Whether a kind of thing the body does not have yet would find a place.
    bool HasFreeSlot { get; }
    int FreeSlots { get; }
}

public static class ItemStocks
{
    // What is spent when nobody says which unit: the most flawed one.
    public static bool TryWorst(this IItemStock stock, string itemId, out ItemQuality quality)
    {
        int key = stock.NextWorst(itemId, int.MaxValue, out _);
        quality = key > 0 ? ItemQuality.FromKey(key) : ItemQuality.Sound;
        return key >= 0;
    }

    public static int CountOf(this IItemStock stock, string itemId, ItemQuality quality)
        => stock.NextWorst(itemId, quality.Key + 1, out int count) == quality.Key ? count : 0;
}
