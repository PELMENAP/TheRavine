using Unity.Netcode;

public enum CraftRefusal : byte
{
    None,
    Dead,
    Busy,
    BadMix,
    NotMaterial,
    NoStock,
    NoAmbient,
    Tired,
    NoRoom,
    NotReady,
    Off,
    NotProduct,
}

// Surroundings a creature chooses to work in; they shift the mix, and only as strongly as they are there.
public enum CraftAmbient : byte
{
    None,
    Hearth,
    Frost,
}

// Names for a reader; every effect follows the continuous flaw.
public enum CraftClass : byte
{
    Scrap,
    Rough,
    Working,
    Sound,
}

// What a creature learns from an attempt, the same for a player and for an agent.
public struct CraftOutcome : INetworkSerializable
{
    public CraftRefusal Refusal;
    public byte Number;
    // 0 when nothing was made.
    public ushort ResultId;
    public byte Units;
    public byte Match;
    public byte Flaw;
    // The axis that is furthest off, for scrap as well.
    public byte Defect;
    public MaterialVector Error;

    public readonly bool Refused => Refusal != CraftRefusal.None;
    public readonly bool Made => Refusal == CraftRefusal.None && Units > 0;
    // Only a sound result shows what the recipe is.
    public readonly bool Teaches => Made && Flaw == 0;
    public readonly ItemQuality Quality => Units > 0 ? new ItemQuality(Flaw, Flaw > 0 ? Defect : (byte)0) : ItemQuality.Sound;

    public static CraftOutcome Refuse(CraftRefusal refusal) => new() { Refusal = refusal };

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref Refusal);
        serializer.SerializeValue(ref Number);
        serializer.SerializeValue(ref ResultId);
        serializer.SerializeValue(ref Units);
        serializer.SerializeValue(ref Match);
        serializer.SerializeValue(ref Flaw);
        serializer.SerializeValue(ref Defect);
        serializer.SerializeValue(ref Error.hardness);
        serializer.SerializeValue(ref Error.binding);
        serializer.SerializeValue(ref Error.energy);
        serializer.SerializeValue(ref Error.conductivity);
        serializer.SerializeValue(ref Error.bioactivity);
        serializer.SerializeValue(ref Error.mass);
    }
}
