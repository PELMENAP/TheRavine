public static class KinObserver
{
    public static int ColonyId { get; private set; } = ColonyPhenotype.NoColony;

    public static void Set(int colonyId) => ColonyId = colonyId < 0 ? ColonyPhenotype.NoColony : colonyId;

    public static void Clear()
    {
        ColonyId = ColonyPhenotype.NoColony;
        LabelView.ClearObserver();
    }

    public static bool IsKin(int colonyId) => colonyId >= 0 && colonyId == ColonyId;
}
