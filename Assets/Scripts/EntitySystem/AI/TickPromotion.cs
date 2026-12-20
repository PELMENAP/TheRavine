// Urgent promotion: moves agents that asked for an immediate tick into the batch about to run by swapping snapshot
// slots. The snapshot order changes, the persistent ManagerIndex of nobody does.
public static class TickPromotion
{
    // `snapshot[0..tickCount)` is the window, `cursor..cursor + batch` the batch; `tickCount` grows by one for every
    // displaced agent that has to be appended. Returns the number of agents promoted.
    public static int Promote(EntityModel[] snapshot, ref int tickCount, int cursor, int batch, UrgentTickQueue urgent)
    {
        int due = urgent.Count;
        if (due == 0) return 0;

        int promoted = 0;
        int batchEnd = cursor + batch;
        int slot = cursor;
        int keep = 0;
        for (int i = 0; i < due; i++)
        {
            var e = urgent.At(i);
            int from = e.TickSlot;
            bool placed = !e.IsDisposed && !e.IsDeathPending && from >= 0 && from < tickCount
                       && ReferenceEquals(snapshot[from], e);
            if (!placed || (from >= cursor && from < batchEnd))
            {
                e.ClearTickDue();
                continue;
            }
            if (slot >= batchEnd)
            {
                urgent.Keep(keep++, e);
                continue;
            }

            var displaced = snapshot[slot];
            if (from >= batchEnd)
            {
                snapshot[from] = displaced;
                if (displaced != null) displaced.TickSlot = from;
            }
            else if (tickCount < snapshot.Length)
            {
                snapshot[tickCount] = displaced;
                if (displaced != null) displaced.TickSlot = tickCount;
                tickCount++;
            }
            else
            {
                e.ClearTickDue();
                continue;
            }
            snapshot[slot] = e;
            e.TickSlot = slot;
            slot++;
            promoted++;
            e.ClearTickDue();
        }
        urgent.Truncate(keep);
        return promoted;
    }
}
