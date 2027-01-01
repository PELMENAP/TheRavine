using Unity.Mathematics;

using TheRavine.EntityControl;

// What the buildings and the nest of a colony offer to others: trade at a post and rest for guests. No building is made for it:
// the genes of the plan decide which site serves.
public static class SiteServices
{
    // A standing site with enough of its plan given to storage and enough of its cells standing.
    public static bool IsTradingPost(BuildSite site, SimulationRules rules)
        => site.Active && site.Plan.CellCount > 0 && site.Plan.StorageShare >= rules.PostStorageShare &&
           (double)site.Standing / site.Plan.CellCount + 1e-6 >= rules.PostStandingShare;

    // The colony whose post serves a trade made at p: one whose post covers p, otherwise the nearest one with a post whose nest holds p.
    public static ColonyState PostAt(ColonyRegistry colonies, float2 p, SimulationRules rules)
    {
        ColonyState near = null;
        float best = float.MaxValue;
        for (int c = 0; c < colonies.Count; c++)
        {
            var colony = colonies[c];
            if (colony.IsWild || colony.MemberCount <= 0 || colony.Sites == null) continue;

            bool post = false;
            var slots = colony.Sites.Slots;
            for (int i = 0; i < slots.Length; i++)
            {
                if (!IsTradingPost(slots[i], rules)) continue;
                if (slots[i].Covers(p)) return colony;
                post = true;
            }
            if (!post || colony.Nest == null || !colony.Nest.Contains(p)) continue;
            float d = math.distancesq(colony.Nest.Position, p);
            if (d >= best) continue;
            best = d;
            near = colony;
        }
        return near;
    }

    // A trading place: a post, or the nest of any civil colony.
    public static bool CanTradeAt(ColonyRegistry colonies, float2 p, SimulationRules rules)
        => PlayerMarket.AtCivilNest(colonies, p) || PostAt(colonies, p, rules) != null;

    public static TradeFee FeeAt(ColonyRegistry colonies, float2 p, SimulationRules rules)
    {
        var post = PostAt(colonies, p, rules);
        return post != null
            ? new TradeFee(WorldEconomy.AccountOf(post), rules.PostFee)
            : new TradeFee(MoneyAccounts.Vault, rules.NestFee);
    }

    // The account that plays against whoever puts a coin into a machine at p: the colony of the post there, the colony of the nest, or the vault.
    public static int HouseAt(ColonyRegistry colonies, float2 p, SimulationRules rules)
    {
        ColonyState house = PostAt(colonies, p, rules) ?? HostAt(colonies, null, p);
        return house != null ? WorldEconomy.AccountOf(house) : MoneyAccounts.Vault;
    }

    // The civil colony whose nest holds p and which a body of another colony is a guest of.
    public static ColonyState HostAt(ColonyRegistry colonies, ColonyState own, float2 p)
    {
        var host = colonies.NestAt(p);
        return host != null && host != own && !host.IsWild && host.MemberCount > 0 ? host : null;
    }
}

// The paid stay of a body resting in a nest that is not its own: one fee per interval, in advance.
public struct GuestRest
{
    private int _host;
    private float _paid;

    // True while the guest heals as at its own nest. payer is the account of the body or of its colony.
    public bool Step(WorldEconomy economy, ColonyState host, int payer, float dt, SimulationRules rules)
    {
        if (economy == null || host == null) return false;
        if (_host != host.ColonyId)
        {
            _host = host.ColonyId;
            _paid = 0f;
        }
        if (_paid <= 0f)
        {
            if (!economy.TryPayRest(payer, host)) return false;
            _paid = rules.GuestRestInterval;
        }
        _paid -= dt;
        return true;
    }
}
