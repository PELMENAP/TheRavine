using System;

[Serializable]
public struct GuideSettings
{
    public float StartSeconds;
    public float ShowSeconds;
    public float RestSeconds;
    public float GapSeconds;
    public float MoveSeconds;
    public float PickUpRange;
    public float HurtBelow;

    public static GuideSettings Default => new()
    {
        StartSeconds = 6f,
        ShowSeconds = 30f,
        RestSeconds = 90f,
        GapSeconds = 3f,
        MoveSeconds = 1f,
        PickUpRange = 10f,
        HurtBelow = 0.6f,
    };
}
