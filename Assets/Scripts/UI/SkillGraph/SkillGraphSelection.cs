// Pure selection/hover state for the skill graph. Hover never overwrites Selected.
public sealed class SkillGraphSelection
{
    public int Selected { get; private set; } = -1;
    public int Hovered { get; private set; } = -1;

    public bool HasFocus => Selected >= 0 || Hovered >= 0;

    public bool Select(int skill)
    {
        if (Selected == skill) return false;
        Selected = skill;
        return true;
    }

    public bool Hover(int skill)
    {
        if (Hovered == skill) return false;
        Hovered = skill;
        return true;
    }

    public bool Unhover(int skill)
    {
        if (Hovered != skill) return false;
        Hovered = -1;
        return true;
    }

    public void ClearSelected() => Selected = -1;

    public void Clear()
    {
        Selected = -1;
        Hovered = -1;
    }

    public bool IsIncident(int from, int to)
        => (Selected >= 0 && (from == Selected || to == Selected))
        || (Hovered >= 0 && (from == Hovered || to == Hovered));

    public void Prune(SkillGraphSnapshot snapshot)
    {
        if (snapshot == null)
        {
            Clear();
            return;
        }
        if (Selected >= 0 && snapshot.SlotOf(Selected) < 0) Selected = -1;
        if (Hovered >= 0 && snapshot.SlotOf(Hovered) < 0) Hovered = -1;
    }
}
