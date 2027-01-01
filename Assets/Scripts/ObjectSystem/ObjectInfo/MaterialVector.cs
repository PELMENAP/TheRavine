using System;
using UnityEngine;

public enum MaterialAxis : byte
{
    Hardness = 0,
    Binding = 1,
    Energy = 2,
    Conductivity = 3,
    Bioactivity = 4,
    Mass = 5
}

// What a stuff is made like, each axis in 0..1. The same six axes serve as a shift and as the error of a mix, then with a sign.
[Serializable]
public struct MaterialVector
{
    public const int Axes = 6;

    public float hardness;
    public float binding;
    public float energy;
    public float conductivity;
    public float bioactivity;
    public float mass;

    public MaterialVector(float hardness, float binding, float energy, float conductivity, float bioactivity, float mass)
    {
        this.hardness = hardness;
        this.binding = binding;
        this.energy = energy;
        this.conductivity = conductivity;
        this.bioactivity = bioactivity;
        this.mass = mass;
    }

    public float this[int axis]
    {
        readonly get => axis switch
        {
            0 => hardness,
            1 => binding,
            2 => energy,
            3 => conductivity,
            4 => bioactivity,
            5 => mass,
            _ => 0f,
        };
        set
        {
            switch (axis)
            {
                case 0: hardness = value; break;
                case 1: binding = value; break;
                case 2: energy = value; break;
                case 3: conductivity = value; break;
                case 4: bioactivity = value; break;
                case 5: mass = value; break;
            }
        }
    }

    public readonly bool IsFinite
    {
        get
        {
            for (int i = 0; i < Axes; i++)
                if (float.IsNaN(this[i]) || float.IsInfinity(this[i])) return false;
            return true;
        }
    }

    public readonly MaterialVector Scaled(float by)
        => new(hardness * by, binding * by, energy * by, conductivity * by, bioactivity * by, mass * by);
}
