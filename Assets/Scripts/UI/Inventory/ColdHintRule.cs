namespace TheRavine.Inventory
{
    public static class ColdHintRule
    {
        public static bool ShouldShow(bool night, bool inNest, float coldDrain, bool alreadyShown) =>
            !alreadyShown && night && !inNest && coldDrain > 1f;
    }
}
