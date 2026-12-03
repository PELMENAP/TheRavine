namespace TheRavine.EntityControl
{
    public interface ICreatureMind
    {
        CreatureDecision Decide(in CreatureSenses senses);
    }
}
