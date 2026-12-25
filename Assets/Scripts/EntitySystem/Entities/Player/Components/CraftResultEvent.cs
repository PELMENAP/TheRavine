namespace TheRavine.EntityControl
{
    // The answer to one attempt. Of a refused one nothing was taken; otherwise of each part what was put in less what came back.
    public struct CraftResultEvent : IGameEvent
    {
        public CraftMix Mix;
        public CraftMix Returned;
        public CraftOutcome Outcome;
    }
}
