using Unity.Mathematics;
using UnityEngine;

namespace TheRavine.EntitySystem.Biosphere
{
    public sealed class CellLook
    {
        public int SpeciesCount;
        public int TypeCount;
        public string[] SpeciesName;
        public CellShape[] SpeciesShape;
        public Color[] SpeciesColor;
        public bool[] SpeciesWeb;
        public float[] TypeScale;
        public Color[] TypeTint;
        public float CellSize;
        public float EnergyScaleMin;
        public float EnergyMax;
        public float Radius;
        public float RefreshDistance;
        public int MaxInstances;
        public float WebAlpha;
        public float WebDensityRef;

        public int Groups => SpeciesCount * TypeCount;

        public static CellLook Build(SimulationRules rules)
        {
            var species = rules.BiosphereSpecies;
            var types = rules.BiosphereCellTypes;
            var look = new CellLook
            {
                SpeciesCount    = math.clamp(species.Length, 1, CellProgram.MaxSpecies),
                TypeCount       = math.clamp(types.Length, 1, CellProgram.MaxTypes),
                CellSize        = math.max(rules.BiosphereViewCellSize, 0.01f),
                EnergyScaleMin  = math.saturate(rules.BiosphereViewEnergyScaleMin),
                EnergyMax       = math.max(rules.BuildBiosphereParams().EnergyMax, 1e-3f),
                Radius          = math.max(rules.BiosphereViewRadius, 0f),
                RefreshDistance = math.max(rules.BiosphereViewRefreshDistance, 0.1f),
                MaxInstances    = math.max(rules.BiosphereViewMaxInstances, 0),
                WebAlpha        = math.saturate(rules.MyceliumWebAlpha),
                WebDensityRef   = math.clamp(rules.MyceliumWebDensityRef, 0.05f, 1f)
            };

            look.SpeciesName  = new string[look.SpeciesCount];
            look.SpeciesShape = new CellShape[look.SpeciesCount];
            look.SpeciesColor = new Color[look.SpeciesCount];
            look.SpeciesWeb   = new bool[look.SpeciesCount];
            for (int k = 0; k < look.SpeciesCount; k++)
            {
                look.SpeciesName[k]  = string.IsNullOrEmpty(species[k].name) ? "species " + k : species[k].name;
                look.SpeciesShape[k] = species[k].shape;
                look.SpeciesColor[k] = species[k].color;
                look.SpeciesWeb[k]   = species[k].myceliumWeb;
            }

            look.TypeScale = new float[look.TypeCount];
            look.TypeTint  = new Color[look.TypeCount];
            for (int t = 0; t < look.TypeCount; t++)
            {
                look.TypeScale[t] = math.max(types[t].visualScale, 0f);
                look.TypeTint[t]  = types[t].visualTint;
            }
            return look;
        }

        public Color ColorOf(int species, int type)
        {
            Color a = SpeciesColor[species];
            Color b = TypeTint[type];
            return new Color(math.saturate(a.r * b.r), math.saturate(a.g * b.g), math.saturate(a.b * b.b), 1f);
        }
    }
}
