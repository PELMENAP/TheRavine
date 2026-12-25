using UnityEngine;

using TheRavine.Generator;

// What a thing that needs a tool costs whoever mines it.
public static class MiningLaw
{
    public static bool IsTool(ObjectInfo tool) => tool != null && tool.MineSpeed > 0f;

    public static bool CanMine(ObjectInfo target, ObjectInfo tool)
        => IsTool(tool) && target != null && target.NeedsTool && target.InventoryItemInfo != null;

    public static float Seconds(ObjectInfo tool, float ruleSeconds) => ruleSeconds / tool.MineSpeed;
}

// One block under the tool: it counts only while the same block stands where the work began.
public struct MiningWork
{
    public long Cell;
    public byte Level;
    public ObjectInfo Tool;
    private int prefabId;
    private Vector3 at;
    private double until;

    public readonly bool Active => Tool != null;

    public static MiningWork Begin(long cell, byte level, in ObjectInstInfo target, ObjectInfo tool, double now, float ruleSeconds) => new()
    {
        Cell = cell, Level = level, Tool = tool, prefabId = target.PrefabID, at = target.Position,
        until = now + MiningLaw.Seconds(tool, ruleSeconds),
    };

    public readonly bool IsOn(in ObjectInstInfo target) => target.PrefabID == prefabId && target.Position == at;

    public readonly bool Done(double now) => now >= until;
}
