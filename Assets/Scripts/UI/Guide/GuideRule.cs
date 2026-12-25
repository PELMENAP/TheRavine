// Which lesson fits the moment: the first open topic whose situation is present, needs of the body before needs of the colony.
public static class GuideRule
{
    public static int Bit(GuideTopic topic) => 1 << (int)topic;

    public static int AllMask => (1 << (int)GuideTopic.Count) - 1;

    public static GuideTopic TopicOf(GuideLesson lesson) => lesson switch
    {
        GuideLesson.Move => GuideTopic.Move,
        GuideLesson.PickUp => GuideTopic.PickUp,
        GuideLesson.Eat or GuideLesson.FindFood => GuideTopic.Eat,
        GuideLesson.FindNest or GuideLesson.JoinNest => GuideTopic.Colony,
        GuideLesson.GetFood or GuideLesson.GetFuel or GuideLesson.SelectItem or GuideLesson.CarryHome or GuideLesson.Deposit => GuideTopic.Deposit,
        GuideLesson.Build or GuideLesson.BuildNoMaterial => GuideTopic.Build,
        GuideLesson.Rest => GuideTopic.Rest,
        GuideLesson.Board => GuideTopic.Board,
        GuideLesson.Court => GuideTopic.Court,
        GuideLesson.Skills => GuideTopic.Skills,
        GuideLesson.Chronicle => GuideTopic.Chronicle,
        GuideLesson.Strike => GuideTopic.Strike,
        GuideLesson.Guard => GuideTopic.Guard,
        GuideLesson.Terminal => GuideTopic.Terminal,
        GuideLesson.SlotMachine => GuideTopic.SlotMachine,
        _ => GuideTopic.Count,
    };

    // `closed` holds the topics already learned or resting, `learned` only the learned ones.
    public static GuideLesson Select(in GuideFacts f, int closed, int learned, float pickUpRange)
    {
        if (Open(closed, GuideTopic.Move)) return GuideLesson.Move;
        if (f.Body && f.Struck)
        {
            if (Open(closed, GuideTopic.Strike)) return GuideLesson.Strike;
            if (Open(closed, GuideTopic.Guard)) return GuideLesson.Guard;
        }
        if (Open(closed, GuideTopic.Eat) && f.Body && f.Hungry)
        {
            if (f.HasFood) return GuideLesson.Eat;
            if (f.FoodSeen) return GuideLesson.FindFood;
        }
        if (Open(closed, GuideTopic.Rest) && f.Body && f.Hurt && !f.Hungry) return GuideLesson.Rest;
        if (Open(closed, GuideTopic.Terminal) && f.AtTerminal) return GuideLesson.Terminal;
        if (Open(closed, GuideTopic.SlotMachine) && f.AtSlotMachine) return GuideLesson.SlotMachine;
        if (Open(closed, GuideTopic.PickUp) && (!f.Body || f.FoodSeen && f.FoodDistance <= pickUpRange)) return GuideLesson.PickUp;
        if (Open(closed, GuideTopic.Colony) && f.Body && !f.HasColony)
        {
            if (f.JoinSecondsLeft > 0f && f.JoinSecondsLeft < f.JoinSeconds) return GuideLesson.JoinNest;
            if (f.NestSeen) return GuideLesson.FindNest;
        }
        if (Open(closed, GuideTopic.Deposit) && f.Body && f.HasTask)
        {
            GuideLesson step = DepositStep(in f);
            if (step != GuideLesson.None) return step;
        }
        if (Open(closed, GuideTopic.Build) && f.HasSite) return f.MaterialHeld ? GuideLesson.Build : GuideLesson.BuildNoMaterial;
        if (!f.Body || !f.HasColony) return GuideLesson.None;

        if (Open(closed, GuideTopic.Board) && f.AtNest) return GuideLesson.Board;
        if (Open(closed, GuideTopic.Court) && f.CourtReady) return GuideLesson.Court;
        bool worked = (learned & (Bit(GuideTopic.Deposit) | Bit(GuideTopic.Build))) != 0;
        if (!worked) return GuideLesson.None;
        if (Open(closed, GuideTopic.Skills)) return GuideLesson.Skills;
        return Open(closed, GuideTopic.Chronicle) ? GuideLesson.Chronicle : GuideLesson.None;
    }

    // What is left until the step is done, in its own unit; negative when the lesson has no such measure.
    public static float Remaining(GuideLesson lesson, in GuideFacts f) => lesson switch
    {
        GuideLesson.FindFood => f.FoodDistance,
        GuideLesson.FindNest or GuideLesson.CarryHome => f.NestDistance,
        GuideLesson.JoinNest => f.JoinSecondsLeft,
        GuideLesson.Build => f.SiteDistance,
        GuideLesson.GetFuel when f.FuelSeen => f.FuelDistance,
        _ => -1f,
    };

    // Fuel is asked for only when it lies in sight or the world has a source of it.
    private static GuideLesson DepositStep(in GuideFacts f)
    {
        if (!f.HasTaskItem)
        {
            if (f.TaskKind == TaskKind.BringFood) return GuideLesson.GetFood;
            return f.TaskKind == TaskKind.BringFuel && (f.FuelSeen || f.FuelSourceName != null) ? GuideLesson.GetFuel : GuideLesson.None;
        }
        if (!f.TaskItemActive) return GuideLesson.SelectItem;
        return f.AtNest ? GuideLesson.Deposit : GuideLesson.CarryHome;
    }

    private static bool Open(int closed, GuideTopic topic) => (closed & Bit(topic)) == 0;
}
