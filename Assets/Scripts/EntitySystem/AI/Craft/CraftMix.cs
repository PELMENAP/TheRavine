using Unity.Netcode;

// What goes into one attempt: up to five materials by object id and their units. A fixed size, so it travels in a request as it is.
public struct CraftMix : INetworkSerializable
{
    public const int MaxParts = 5;

    public byte Count;
    private ushort id0, id1, id2, id3, id4;
    private byte units0, units1, units2, units3, units4;

    public readonly int IdAt(int part) => part switch { 0 => id0, 1 => id1, 2 => id2, 3 => id3, 4 => id4, _ => 0 };

    public readonly int UnitsAt(int part) => part switch { 0 => units0, 1 => units1, 2 => units2, 3 => units3, 4 => units4, _ => 0 };

    public readonly int TotalUnits
    {
        get
        {
            int total = 0;
            for (int i = 0; i < Count && i < MaxParts; i++) total += UnitsAt(i);
            return total;
        }
    }

    // A sixth part or a number outside its field spoils the mix instead of being cut to fit.
    public void Add(int id, int units)
    {
        if (Count >= MaxParts || id <= 0 || id > ushort.MaxValue || units <= 0 || units > byte.MaxValue)
        {
            Count = byte.MaxValue;
            return;
        }
        Set(Count++, id, units);
    }

    private void Set(int part, int id, int units)
    {
        switch (part)
        {
            case 0: id0 = (ushort)id; units0 = (byte)units; break;
            case 1: id1 = (ushort)id; units1 = (byte)units; break;
            case 2: id2 = (ushort)id; units2 = (byte)units; break;
            case 3: id3 = (ushort)id; units3 = (byte)units; break;
            case 4: id4 = (ushort)id; units4 = (byte)units; break;
        }
    }

    // Equal ids become one part and the parts are sorted by id, so the order of the slots cannot change a sum. False when the mix is out of bounds.
    public readonly bool TryNormalise(int minUnits, int maxUnitsPerPart, out CraftMix mix)
    {
        // A copy: the caller may ask for the result in the very variable it calls this on.
        CraftMix from = this;
        mix = default;
        if (from.Count == 0 || from.Count > MaxParts) return false;

        for (int i = 0; i < from.Count; i++)
        {
            int id = from.IdAt(i), units = from.UnitsAt(i);
            if (id == 0 || units == 0) return false;

            int at = 0;
            while (at < mix.Count && mix.IdAt(at) < id) at++;
            if (at < mix.Count && mix.IdAt(at) == id) units += mix.UnitsAt(at);
            else
            {
                for (int k = mix.Count; k > at; k--) mix.Set(k, mix.IdAt(k - 1), mix.UnitsAt(k - 1));
                mix.Count++;
            }
            if (units > maxUnitsPerPart) return false;
            mix.Set(at, id, units);
        }
        return mix.TotalUnits >= minUnits;
    }

    public readonly int UnitsOf(int id)
    {
        for (int i = 0; i < Count && i < MaxParts; i++)
            if (IdAt(i) == id) return UnitsAt(i);
        return 0;
    }

    // Both normalised.
    public readonly bool Same(in CraftMix other)
    {
        if (Count != other.Count) return false;
        for (int i = 0; i < Count && i < MaxParts; i++)
            if (IdAt(i) != other.IdAt(i) || UnitsAt(i) != other.UnitsAt(i)) return false;
        return true;
    }

    // The same parts with other units: what came back of each.
    public void SetUnits(int part, int units) => Set(part, IdAt(part), units);

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref Count);
        serializer.SerializeValue(ref id0);
        serializer.SerializeValue(ref id1);
        serializer.SerializeValue(ref id2);
        serializer.SerializeValue(ref id3);
        serializer.SerializeValue(ref id4);
        serializer.SerializeValue(ref units0);
        serializer.SerializeValue(ref units1);
        serializer.SerializeValue(ref units2);
        serializer.SerializeValue(ref units3);
        serializer.SerializeValue(ref units4);
    }
}
