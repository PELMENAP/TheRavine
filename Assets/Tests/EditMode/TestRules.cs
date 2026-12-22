using System.Reflection;
using UnityEngine;

public static class TestRules
{
    public static SimulationRules Bind()
    {
        var rules = ScriptableObject.CreateInstance<SimulationRules>();
        LeversOff(rules);
        SimulationRules.Bind(rules);
        return rules;
    }

    // The exact step: every critter thinks, searches and treads every tick. A test of a lever turns that one on.
    public static void LeversOff(SimulationRules rules)
        => typeof(SimulationRules).GetField("lifeLeversEnabled", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(rules, false);

    public static void Release(SimulationRules rules)
    {
        SimulationRules.Bind(null);
        if (rules != null) Object.DestroyImmediate(rules);
    }
}
