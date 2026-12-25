namespace TheRavine.EntityControl
{
    // The answer to a request to take one unit apart. Of a refused one nothing was taken.
    public struct TakeApartResultEvent : IGameEvent
    {
        public int ObjectId;
        public ItemQuality Quality;
        public CraftRefusal Refusal;
        public CraftMix Returned;
    }
}
