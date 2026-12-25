using Unity.Mathematics;

using TheRavine.Extensions;
using TheRavine.Generator;

// The materials on the ground around one body, the nearest first, and the mix they give. One buffer serves every body in turn: what it holds
// is stale as soon as the next body looks.
public sealed class CraftReach
{
    public struct Source
    {
        public long  Cell;
        public int   PrefabId;
        public int   Amount;
        public float DistanceSq;
    }

    private const int Capacity = 16;
    private const int MaxSites = 8;

    private readonly Source[] _sources = new Source[Capacity];
    private readonly BuildSite[] _sites = new BuildSite[MaxSites];
    private int _count, _siteCount;
    private uint _used;
    private CraftCatalog _catalog;
    private float2 _self;
    private float _reach;
    private bool _food;

    public int Count => _count;
    public ref readonly Source At(int index) => ref _sources[index];

    // Whether the last mix takes that source.
    public bool Takes(int index) => (_used & (1u << index)) != 0u;

    // food is whether an item of food can be lifted at all: without the index of food nobody knows its state.
    public CraftReach Begin(CraftCatalog catalog, ColonyRegistry colonies, in float2 self, float reach, bool food)
    {
        _count = 0;
        _siteCount = 0;
        _used = 0u;
        _catalog = catalog;
        _self = self;
        _reach = reach;
        _food = food;
        if (colonies == null) return this;

        for (int c = 0; c < colonies.Count && _siteCount < MaxSites; c++)
        {
            BuildSiteBoard board = colonies[c].Sites;
            if (board == null) continue;
            for (int s = 0; s < board.Slots.Length && _siteCount < MaxSites; s++)
            {
                BuildSite site = board.Slots[s];
                if (!site.Active) continue;
                float2 away = math.abs(self - site.Position) - new float2(site.Plan.HalfX + 1, site.Plan.HalfY + 1) * MapGenerator.BuildScale;
                if (math.cmax(away) <= reach) _sites[_siteCount++] = site;
            }
        }
        return this;
    }

    // A pile counts as a whole or not at all. What stands on a cell of a plan is a building, not a thing that lies about.
    public void Offer(in ObjectInstInfo inst, ObjectInfo info, long cell, float distanceSq)
    {
        if (!_catalog.IsMaterial(inst.PrefabID) || (_count == Capacity && distanceSq >= _sources[Capacity - 1].DistanceSq)) return;
        if (!WorldEdits.InReach(_self, cell, _reach)) return;
        if (info.IsFood && (!_food || inst.Amount != 1 || info.FoodKind == FoodKind.Meat)) return;
        for (int s = 0; s < _siteCount; s++)
            if (_sites[s].TryFindCell(cell, 0, out _)) return;

        int at = _count < Capacity ? _count++ : Capacity - 1;
        for (; at > 0 && _sources[at - 1].DistanceSq > distanceSq; at--) _sources[at] = _sources[at - 1];
        _sources[at] = new Source { Cell = cell, PrefabId = inst.PrefabID, Amount = inst.Amount, DistanceSq = distanceSq };
    }

    // What the hands hold and the nearest sources, each a part of its own, until there are five. One that would break the bounds of a part is passed over.
    // Empty when this is too little for an attempt.
    public CraftMix Mix(int heldId, int heldAmount, in SimulationRules.RulesFrame r)
    {
        _used = 0u;
        var gathered = new CraftMix();
        if (heldAmount > r.CraftMaxUnitsPerPart) return default;
        if (heldAmount > 0) gathered.Add(heldId, heldAmount);
        for (int i = 0; i < _count && gathered.Count < CraftMix.MaxParts; i++)
        {
            ref readonly Source s = ref _sources[i];
            int units = s.Amount;
            for (int p = 0; p < gathered.Count; p++)
                if (gathered.IdAt(p) == s.PrefabId) units += gathered.UnitsAt(p);
            if (units > r.CraftMaxUnitsPerPart) continue;
            gathered.Add(s.PrefabId, s.Amount);
            _used |= 1u << i;
        }
        return gathered.TryNormalise(r.CraftMinUnits, r.CraftMaxUnitsPerPart, out CraftMix mix) ? mix : default;
    }
}
