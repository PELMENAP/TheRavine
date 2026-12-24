// What the guide knows of the moment. It holds only what the body and the interface already show the player.
public struct GuideFacts
{
    // False while the vitals of the body are not readable here (a remote owner, a dead or a loading body).
    public bool Body;
    public bool Hungry;
    public bool Hurt;
    public bool HasColony;
    public bool AtNest;
    public bool CourtReady;
    public float JoinSeconds;
    public float JoinSecondsLeft;

    public bool NestSeen;
    public float NestDistance;
    public int NestSector;

    public bool FoodSeen;
    public float FoodDistance;
    public int FoodSector;

    public bool HasTask;
    public TaskKind TaskKind;
    public bool HasSite;
    public bool MaterialHeld;
    public float SiteDistance;
    public int SiteSector;

    public bool HasFood;
    public bool HasTaskItem;
    public bool TaskItemActive;
    public string FoodName;
    public string TaskItemName;
    public string MaterialName;
}
