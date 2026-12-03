using System.Collections.Generic;

namespace TheRavine.EntityControl
{
    public sealed class ScriptedMind : ICreatureMind
    {
        private readonly List<CreatureDecision> script;
        private int cursor;

        public ScriptedMind(IEnumerable<CreatureDecision> decisions) => script = new List<CreatureDecision>(decisions);

        public bool Finished => cursor >= script.Count;

        public CreatureDecision Decide(in CreatureSenses senses)
            => cursor < script.Count ? script[cursor++] : default;
    }
}
