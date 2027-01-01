// The station plays on whether anybody listens or not: the clock of the world says which song is on and how far it is.
public static class RadioProgramme
{
    // False when there is nothing to play. Songs without a length are passed over.
    public static bool TryLocate(float[] lengths, double time, out int index, out float offset)
    {
        index = -1;
        offset = 0f;
        double total = 0d;
        for (int i = 0; lengths != null && i < lengths.Length; i++) total += lengths[i];
        if (!(total > 0d)) return false;

        double at = time % total;
        if (at < 0d) at += total;
        for (int i = 0; i < lengths.Length; i++)
        {
            if (!(lengths[i] > 0f)) continue;
            index = i;
            if (at < lengths[i])
            {
                offset = (float)at;
                return true;
            }
            at -= lengths[i];
        }
        return true;
    }

    // The next song that has a length, the same one when there is no other.
    public static int Next(float[] lengths, int index)
    {
        for (int step = 1; step <= lengths.Length; step++)
        {
            int next = (index + step) % lengths.Length;
            if (lengths[next] > 0f) return next;
        }
        return index;
    }
}
