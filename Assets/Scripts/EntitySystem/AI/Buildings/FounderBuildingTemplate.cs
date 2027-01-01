using System;
using Unity.Mathematics;
using UnityEngine;

// Means of the ten building genes for the founders of a colony, with a spread. Founders draw around the means; nothing keeps
// their descendants there, so selection moves the colony away from the template as it does from any other starting point.
[CreateAssetMenu(fileName = "FounderBuilding", menuName = "Ravine/Founder Building Template")]
public sealed class FounderBuildingTemplate : ScriptableObject
{
    [SerializeField] private float radius = 2f;
    [SerializeField] private float elongation;
    [SerializeField] private float wallDensity = 0.8f;
    [SerializeField] private float roofShare = 0.5f;
    [SerializeField] private float height = 1f;
    [SerializeField] private float openings = 1f;
    [SerializeField] private float openingAngle = 0.25f;
    [SerializeField] private float storageShare;
    [SerializeField] private float symmetry = 0.5f;
    [SerializeField] private float material = 0.5f;

    [Range(0f, 1f), Tooltip("Half-width of the founder draw around each mean, as a share of the gene's range.")]
    [SerializeField] private float spread = 0.1f;

    public void WriteMean(ref GeneticParameters genes) => Write(ref genes, 0f);

    public void WriteFounder(ref GeneticParameters genes) => Write(ref genes, spread);

    private void Write(ref GeneticParameters genes, float width)
    {
        Span<float> span = GeneticParameters.AsSpan(ref genes);
        Set(span, GeneticParameters.IdxBuildRadius, radius, width);
        Set(span, GeneticParameters.IdxBuildElongation, elongation, width);
        Set(span, GeneticParameters.IdxBuildWallDensity, wallDensity, width);
        Set(span, GeneticParameters.IdxBuildRoofShare, roofShare, width);
        Set(span, GeneticParameters.IdxBuildHeight, height, width);
        Set(span, GeneticParameters.IdxBuildOpenings, openings, width);
        Set(span, GeneticParameters.IdxBuildOpeningAngle, openingAngle, width);
        Set(span, GeneticParameters.IdxBuildStorageShare, storageShare, width);
        Set(span, GeneticParameters.IdxBuildSymmetry, symmetry, width);
        Set(span, GeneticParameters.IdxBuildMaterial, material, width);
    }

    private static void Set(Span<float> genes, int index, float mean, float width)
    {
        var (min, max, _) = GeneticParameters.ParameterRanges[index];
        float value = width > 0f ? mean + RavineRandom.RangeFloat(-1f, 1f) * width * (max - min) : mean;
        genes[index] = math.clamp(value, min, max);
    }
}
