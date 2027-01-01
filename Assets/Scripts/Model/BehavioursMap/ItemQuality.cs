using System;

// The state of one unit of a thing: how far it is from a sound one and in what. The default is sound, so a thing nobody marked is sound.
public readonly struct ItemQuality : IEquatable<ItemQuality>
{
    public const int MaxFlaw = 99;
    // Twice the axes of a material: too little and too much of each.
    public const int MaxDefect = 12;

    public readonly byte Flaw;
    public readonly byte Defect;

    public static ItemQuality Sound => default;

    public ItemQuality(byte flaw, byte defect)
    {
        Flaw = flaw;
        Defect = defect;
    }

    public bool IsSound => Flaw == 0 && Defect == 0;

    // Orders qualities from sound to the most flawed.
    public int Key => Flaw << 8 | Defect;

    public static ItemQuality FromKey(int key) => new((byte)(key >> 8), (byte)key);

    // A flaw names its defect and a defect has a flaw. The rules' step and borders are not asked: a saved thing outlives a change of the rules.
    public static bool IsValid(byte flaw, byte defect) => flaw <= MaxFlaw && defect <= MaxDefect && (flaw == 0) == (defect == 0);

    public bool Equals(ItemQuality other) => Key == other.Key;
    public override bool Equals(object obj) => obj is ItemQuality other && Equals(other);
    public override int GetHashCode() => Key;
    public static bool operator ==(ItemQuality a, ItemQuality b) => a.Key == b.Key;
    public static bool operator !=(ItemQuality a, ItemQuality b) => a.Key != b.Key;
    public override string ToString() => $"{Flaw}/{Defect}";
}
