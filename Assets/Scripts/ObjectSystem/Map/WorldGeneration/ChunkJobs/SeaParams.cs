using Unity.Mathematics;

namespace TheRavine.Generator
{
    // Mask of oceans and dry plains over the landforms; distances are in cells.
    public struct SeaParams
    {
        public float Strength;
        public float OceanFrom, OceanFull;
        public float PlainFull, PlainTo;
        public float OceanFloor, PlainHeight;
        public float OceanRelief, PlainRelief;
        public float StartInner, StartOuter;

        // Share of the start radius that is plain in full; the rest leads to the common terrain.
        private const float StartCore = 0.25f;

        public static SeaParams From(ChunkGenerationSettings s)
        {
            float radius = s.startLandRadius / MapGenerator.TerrainScale;
            return new SeaParams
            {
                Strength = s.seaStrength,
                OceanFrom = s.seaOcean.x,
                OceanFull = s.seaOcean.y,
                PlainFull = s.seaPlain.x,
                PlainTo = s.seaPlain.y,
                OceanFloor = s.seaHeights.x,
                PlainHeight = s.seaHeights.y,
                OceanRelief = s.seaRelief.x,
                PlainRelief = s.seaRelief.y,
                StartInner = radius * StartCore,
                StartOuter = radius
            };
        }

        // 1 at the world origin, 0 beyond the start radius.
        public readonly float StartLand(float x, float y)
        {
            if (StartOuter <= 0f) return 0f;
            return Strength * (1f - math.smoothstep(StartInner, StartOuter, math.length(new float2(x, y))));
        }

        public readonly void Evaluate(float mask, float start, out float ocean, out float plain)
        {
            ocean = Strength * math.smoothstep(OceanFrom, OceanFull, mask) * (1f - start);
            plain = math.max(Strength * (1f - math.smoothstep(PlainFull, PlainTo, mask)), start);
        }
    }
}
