using Unity.Mathematics;
using UnityEngine;

namespace TheRavine.EntitySystem.Critters
{
    public sealed class CritterLook
    {
        public int SpeciesCount;
        public string[] SpeciesName;
        public Color[] SpeciesColor;
        public float[] SpeciesScale;
        public float BaseSize;
        public float Radius;
        public int MaxInstances;
        public float EnergyPerSize;

        public static CritterLook Build(SimulationRules rules)
        {
            var species = rules.CritterSpecies;
            var look = new CritterLook
            {
                SpeciesCount = math.clamp(species.Length, 1, CritterGenome.MaxSpecies),
                BaseSize     = rules.CritterViewBaseSize,
                Radius       = math.max(rules.CritterViewRadius, 0f),
                MaxInstances = math.max(rules.CritterViewMaxInstances, 0),
                EnergyPerSize = rules.BuildCritterParams().EnergyPerSize,
            };
            look.SpeciesName  = new string[look.SpeciesCount];
            look.SpeciesColor = new Color[look.SpeciesCount];
            look.SpeciesScale = new float[look.SpeciesCount];
            for (int k = 0; k < look.SpeciesCount; k++)
            {
                look.SpeciesName[k]  = string.IsNullOrEmpty(species[k].name) ? "species " + k : species[k].name;
                look.SpeciesColor[k] = species[k].color;
                look.SpeciesScale[k] = math.max(species[k].scale, 0.01f);
            }
            return look;
        }
    }
}
