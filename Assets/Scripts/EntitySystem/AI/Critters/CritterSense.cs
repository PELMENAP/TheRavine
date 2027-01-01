namespace TheRavine.EntitySystem.Critters
{
    public static class CritterSense
    {
        public const int PlantDensity = 0;
        public const int PlantGradFwd = 1;
        public const int PlantGradLat = 2;
        public const int FruitDensity = 3;
        public const int BiggerNear   = 4;
        public const int BiggerLat    = 5;
        public const int SmallerNear  = 6;
        public const int SmallerLat   = 7;
        public const int SameNear     = 8;
        public const int AgentNear    = 9;
        public const int AgentLat     = 10;
        public const int Energy       = 11;
        public const int Age          = 12;
        public const int Danger       = 13;
        public const int BiggerFwd    = 14;
        public const int SmallerFwd   = 15;
        public const int WoodDensity  = 16;
        public const int WoodGradLat  = 17;
        public const int StoneDensity = 18;
        public const int StoneGradLat = 19;
        public const int Count        = 20;

        private const int LayoutCheck = 1 / (Count <= CritterGenome.MaxSense ? 1 : 0);
    }

    public static class CritterOutput
    {
        public const int Turn      = 0;
        public const int Speed     = 1;
        public const int Eat       = 2;
        public const int Attack    = 3;
        public const int Reproduce = 4;
        public const int Commit    = 5;
        public const int Count     = 6;

        private const int LayoutCheck = 1 / (Count <= CritterGenome.MaxOutput ? 1 : 0);
    }
}
