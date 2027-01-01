// What the guide knows of the moment. It holds only what the body and the interface already show the player.
public struct GuideFacts
{
    // False while the vitals of the body are not readable here (a remote owner, a dead or a loading body).
    public bool Body;
    public bool Hungry;
    public bool Hurt;
    // Another creature struck the body lately.
    public bool Struck;
    public bool Touch;
    // Bits of the topics whose window the player has switched off.
    public int HiddenTopics;
    public bool HasColony;
    public bool AtNest;
    public bool CourtReady;
    public bool AtTerminal;
    public bool AtSlotMachine;
    public float JoinSeconds;
    public float JoinSecondsLeft;

    public bool NestSeen;
    public float NestDistance;
    public int NestSector;

    public bool FoodSeen;
    public float FoodDistance;
    public int FoodSector;

    // The name of a fuel that falls from something when it dies, such as a tree; null when the world has no source of fuel.
    public string FuelSourceName;
    public bool FuelSeen;
    public float FuelDistance;
    public int FuelSector;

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
