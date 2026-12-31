using UnityEngine;

public static class SkillGraphPalette
{
    public const float NodeSize = 46f;
    public const float RingWidth = 4f;
    public const float EdgeWidth = 2f;
    public const float BridgeWidth = 4f;
    public const float PotentialWidth = 1f;
    public const float PotentialFocusWidth = 1.5f;
    public const float FrameWidth = 1f;
    public const float DashLength = 8f;
    public const float DashGap = 4f;
    public const float PickTolerance = 8f;
    public const float ClickSlop = 4f;
    public const float ContentMargin = 56f;
    public const float MinZoom = 0.5f;
    public const float MaxZoom = 3f;
    public const float ZoomSpeed = 0.1f;
    public const float MenuWidth = 300f;
    public const float MenuHeightGuess = 240f;

    public static readonly Color EdgeGrid = new(214/255f, 210/255f, 196/255f, 0.028f);
    public static readonly Color EdgeRegistration = new(128/255f, 180/255f, 182/255f, 0.15f);
    public static readonly Color EdgeFrontier = new(225/255f, 196/255f, 134/255f, 0.96f);
    public static readonly Color EdgeIsland = new(156/255f, 139/255f, 166/255f, 0.31f);
    public static readonly Color EdgeFrozen = new(193/255f, 113/255f, 89/255f, 0.75f);
    public static readonly Color EdgeMineral = new(128/255f, 180/255f, 182/255f, 1f);
    public static readonly Color EdgePotential = new(195/255f, 190/255f, 168/255f, 0.32f);
    public const float PotentialFocusAlpha = 0.85f;
    public static readonly Color EdgeActive = new(220/255f, 215/255f, 199/255f, 1f);
    public static readonly Color EdgeFrame = new(214/255f, 210/255f, 196/255f, 0.16f);
    public static readonly Color EdgeBridge = new(0.820f, 0.478f, 0.259f, 1f);
    public static readonly Color RingTrack = new(0.839f, 0.824f, 0.769f, 0.16f);
    public static readonly Color TalentLow = new(0.478f, 0.471f, 0.431f, 1f);
    public static readonly Color TalentHigh = new(0.384f, 0.600f, 0.639f, 1f);

    public static Color TalentColor(float talent) => Color.Lerp(TalentLow, TalentHigh, Mathf.Clamp01(talent));

    public static Color EdgeColor(SkillEdgeKind kind)
        => kind switch
        {
            SkillEdgeKind.Active => EdgeActive,
            SkillEdgeKind.Bridge => EdgeBridge,
            SkillEdgeKind.ActiveFrontier => EdgeFrontier,
            SkillEdgeKind.IslandLink => EdgeIsland,
            SkillEdgeKind.PrunedBridge => EdgeFrozen,
            SkillEdgeKind.Frame => EdgeFrame,
            _ => EdgePotential
        };

    public static float EdgeWidthOf(SkillEdgeKind kind)
        => kind == SkillEdgeKind.Active ? EdgeWidth : kind == SkillEdgeKind.Bridge ? BridgeWidth : kind is SkillEdgeKind.Frame or SkillEdgeKind.IslandLink ? FrameWidth : PotentialWidth;
}
