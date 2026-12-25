using System;
using Unity.Mathematics;

using TheRavine.EntityControl;
using TheRavine.ViewControl;

// Fills the facts from the readings the other views use: the body, the colony needs, the boards in sight and the bag.
public sealed class GuideReader
{
    private readonly BodyReading _body = new();

    public GuideFacts Read(PlayerEntity player, GuideState state, in GuideSettings settings)
    {
        var facts = new GuideFacts();
        float2 here = ((float3)player.GetEntityComponent<TransformComponent>().GetEntityPosition()).xz;
        ReadBody(player, here, ref facts, in settings);

        if (player.TryReadNeeds(out ColonyNeedsReading needs))
        {
            facts.HasTask = needs.HasTask;
            facts.TaskKind = needs.HasTask ? needs.TaskKind : TaskKind.None;
            facts.HasSite = needs.HasSite;
            facts.MaterialHeld = needs.MaterialHeld;
            if (needs.HasSite) Aim(here, needs.HasTarget ? needs.SiteTarget : needs.SitePosition, out facts.SiteDistance, out facts.SiteSector);
        }

        bool wantsFood = facts.Hungry && !state.IsLearned(GuideTopic.Eat) || !state.IsLearned(GuideTopic.PickUp);
        if (wantsFood && facts.Body && player.TrySenseFood(out float2 food, out _))
        {
            facts.FoodSeen = true;
            Aim(here, food, out facts.FoodDistance, out facts.FoodSector);
        }
        GuideItems.Read(ref facts);
        if (!WindowTab.IsOnFor(HintAction.Board)) facts.HiddenTopics |= GuideRule.Bit(GuideTopic.Board);
        if (!WindowTab.IsOnFor(HintAction.Skills)) facts.HiddenTopics |= GuideRule.Bit(GuideTopic.Skills);
        if (!WindowTab.IsOnFor(HintAction.Chronicle)) facts.HiddenTopics |= GuideRule.Bit(GuideTopic.Chronicle);
        if (!MarketPanel.Exists || !WindowTab.IsOnFor(HintAction.Market)) facts.HiddenTopics |= GuideRule.Bit(GuideTopic.Terminal);
        else if (!state.IsLearned(GuideTopic.Terminal)) facts.AtTerminal = player.AtMarketTerminal();
        if (!SlotPanel.IsAllowed || !WindowTab.IsOnFor(HintAction.Slot)) facts.HiddenTopics |= GuideRule.Bit(GuideTopic.SlotMachine);
        else if (!state.IsLearned(GuideTopic.SlotMachine)) facts.AtSlotMachine = player.TryFindSlotMachine(out _, out _);
        if (facts.Body && facts.HasTask && facts.TaskKind == TaskKind.BringFuel && !facts.HasTaskItem && !state.IsLearned(GuideTopic.Deposit)
            && player.TrySenseFuel(out float2 fuel))
        {
            facts.FuelSeen = true;
            Aim(here, fuel, out facts.FuelDistance, out facts.FuelSector);
        }
        return facts;
    }

    private void ReadBody(PlayerEntity player, float2 here, ref GuideFacts facts, in GuideSettings settings)
    {
        if (player.TryRead(_body) != BodyReadStatus.Ok) return;
        facts.Body = true;
        facts.Hurt = _body.Health < settings.HurtBelow;
        facts.Struck = player.Body.StruckLately;
        facts.Touch = TouchButton.IsTouchControl();

        bool court = true;
        int count = Math.Min(_body.Count, _body.Rows.Length);
        for (int i = 0; i < count; i++)
        {
            ref readonly Reason row = ref _body.Rows[i];
            if (row.Kind == ReasonKind.Hunger) facts.Hungry = !row.Met;
            if (row.Kind >= ReasonKind.CourtColony) court &= row.Met;
            if (row.Kind != ReasonKind.CourtResidence) continue;
            facts.JoinSeconds = row.Threshold;
            facts.JoinSecondsLeft = math.max(row.Threshold - row.Value, 0f);
        }

        NestState nest = player.Body.Nest;
        facts.HasColony = nest != null;
        facts.CourtReady = facts.HasColony && court;
        facts.AtNest = player.Body.AtNest;
        if (nest != null)
        {
            facts.NestSeen = true;
            Aim(here, nest.Position, out facts.NestDistance, out facts.NestSector);
        }
        else if (ColonyBoard.TryNearest(player.BoardPlaces, here, float.MaxValue, out BoardPlace place))
        {
            facts.NestSeen = true;
            Aim(here, place.Position, out facts.NestDistance, out facts.NestSector);
        }
    }

    private static void Aim(float2 from, float2 to, out float distance, out int sector)
    {
        distance = math.distance(from, to);
        sector = ColonyNeedsView.Sector(to - from, ViewOrientation.Forward, ViewOrientation.Right);
    }
}
