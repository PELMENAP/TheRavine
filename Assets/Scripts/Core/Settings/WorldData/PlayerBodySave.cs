namespace TheRavine.Base
{
    public sealed class PlayerBodySave
    {
        public float[] Genes;
        public float Age;
        public uint MateLoci;
        public int BodyId;
        public int ParentId;
        public int MateId;
        public int ColonyId;

        public PlayerBodySave Clone() => new()
        {
            Genes = Genes != null ? (float[])Genes.Clone() : null,
            Age = Age,
            MateLoci = MateLoci,
            BodyId = BodyId,
            ParentId = ParentId,
            MateId = MateId,
            ColonyId = ColonyId,
        };
    }
}
