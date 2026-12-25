// What a lesson belongs to. A topic is learned once by doing it; the order is the bit order of the saved mask.
public enum GuideTopic : byte
{
    Move,
    PickUp,
    Eat,
    Colony,
    Deposit,
    Build,
    Rest,
    Board,
    Court,
    Skills,
    Chronicle,
    Strike,
    Guard,
    Terminal,
    SlotMachine,
    Count
}

// One thing the guide can say now. Several lessons of one topic are its steps.
public enum GuideLesson : byte
{
    None,
    Move,
    PickUp,
    Eat,
    FindFood,
    FindNest,
    JoinNest,
    GetFood,
    GetFuel,
    SelectItem,
    CarryHome,
    Deposit,
    Build,
    BuildNoMaterial,
    Rest,
    Board,
    Court,
    Skills,
    Chronicle,
    Strike,
    Guard,
    Terminal,
    SlotMachine,
    Count
}
