using System.Reflection;
using UnityEngine;

public static class TestRules
{
    public static SimulationRules Bind()
    {
        var rules = ScriptableObject.CreateInstance<SimulationRules>();
        LeversOff(rules);
        StrainsOff(rules);
        SimulationRules.Bind(rules);
        return rules;
    }

    // The exact step: every critter thinks, searches and treads every tick. A test of a lever turns that one on.
    public static void LeversOff(SimulationRules rules)
        => typeof(SimulationRules).GetField("lifeLeversEnabled", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(rules, false);

    // No strain arises by chance in the middle of a test.
    public static void StrainsOff(SimulationRules rules)
        => typeof(SimulationRules).GetField("critterViralEmergence", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(rules, 0f);

    public static void Release(SimulationRules rules)
    {
        SimulationRules.Bind(null);
        if (rules != null) Object.DestroyImmediate(rules);
    }
}
