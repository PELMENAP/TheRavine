using System;

// Three integer domains that are easy to mix up in the tick. None converts to another or to int implicitly;
// a default value is the invalid index, so a cleared array reads as "not mapped".

// A persistent agent row: EntityModel.ManagerIndex, the index of every per-agent SoA array.
public readonly struct AgentIdx : IEquatable<AgentIdx>
{
    private readonly int _plusOne;

    public AgentIdx(int index) => _plusOne = index < 0 || index == int.MaxValue ? 0 : index + 1;

    public static AgentIdx Invalid => default;
    public bool IsValid => _plusOne > 0;
    public int Value => _plusOne - 1;
    public bool IsBelow(int count) => (uint)(_plusOne - 1) < (uint)count;

    public bool Equals(AgentIdx other) => _plusOne == other._plusOne;
    public override bool Equals(object obj) => obj is AgentIdx other && Equals(other);
    public override int GetHashCode() => _plusOne;
    public override string ToString() => IsValid ? "Agent " + Value : "Agent -";
    public static bool operator ==(AgentIdx a, AgentIdx b) => a._plusOne == b._plusOne;
    public static bool operator !=(AgentIdx a, AgentIdx b) => a._plusOne != b._plusOne;
}

// A position in the temporary storage of one tick batch (survey inputs and outputs); meaningless after the batch.
public readonly struct BatchIdx : IEquatable<BatchIdx>
{
    private readonly int _plusOne;

    public BatchIdx(int index) => _plusOne = index < 0 || index == int.MaxValue ? 0 : index + 1;

    public static BatchIdx Invalid => default;
    public bool IsValid => _plusOne > 0;
    public int Value => _plusOne - 1;
    public bool IsBelow(int count) => (uint)(_plusOne - 1) < (uint)count;

    public bool Equals(BatchIdx other) => _plusOne == other._plusOne;
    public override bool Equals(object obj) => obj is BatchIdx other && Equals(other);
    public override int GetHashCode() => _plusOne;
    public override string ToString() => IsValid ? "Batch " + Value : "Batch -";
    public static bool operator ==(BatchIdx a, BatchIdx b) => a._plusOne == b._plusOne;
    public static bool operator !=(BatchIdx a, BatchIdx b) => a._plusOne != b._plusOne;
}

// A slot of the spatial grid snapshot (EntitySpatialGrid.ModelAt); valid only until the next Rebuild.
public readonly struct GridSlot : IEquatable<GridSlot>
{
    private readonly int _plusOne;

    public GridSlot(int slot) => _plusOne = slot < 0 || slot == int.MaxValue ? 0 : slot + 1;

    public static GridSlot Invalid => default;
    public bool IsValid => _plusOne > 0;
    public int Value => _plusOne - 1;
    public bool IsBelow(int count) => (uint)(_plusOne - 1) < (uint)count;

    public bool Equals(GridSlot other) => _plusOne == other._plusOne;
    public override bool Equals(object obj) => obj is GridSlot other && Equals(other);
    public override int GetHashCode() => _plusOne;
    public override string ToString() => IsValid ? "Slot " + Value : "Slot -";
    public static bool operator ==(GridSlot a, GridSlot b) => a._plusOne == b._plusOne;
    public static bool operator !=(GridSlot a, GridSlot b) => a._plusOne != b._plusOne;
}
