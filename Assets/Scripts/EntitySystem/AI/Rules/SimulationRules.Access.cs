#if UNITY_EDITOR || UNITY_ASSERTIONS || UNITY_ENABLE_CHECKS
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Unity.Mathematics;

public enum RuleEdit : byte
{
    Ok,
    Unknown,
    NotLive,
    OutOfRange
}

// Reading and changing the rules of the running world by field name. The asset itself is never written.
// Only float rules are changed: integers and switches size buffers and create systems when the world starts.
public sealed partial class SimulationRules
{
    private const float LiveRangeFactor = 100f;

    private static SortedDictionary<string, FieldInfo> _scalars;
    [NonSerialized] private Dictionary<string, float> liveOriginals;

    private static SortedDictionary<string, FieldInfo> Scalars
    {
        get
        {
            if (_scalars != null) return _scalars;

            var found = new SortedDictionary<string, FieldInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (FieldInfo field in typeof(SimulationRules).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
            {
                if (!field.IsDefined(typeof(SerializeField), false)) continue;
                Type type = field.FieldType;
                if (type == typeof(float) || type == typeof(int) || type == typeof(bool) || type.IsEnum) found[field.Name] = field;
            }
            return _scalars = found;
        }
    }

    public IReadOnlyCollection<string> LiveChanges => liveOriginals != null ? liveOriginals.Keys : Array.Empty<string>();

    public static int FindNames(string part, List<string> into, int limit)
    {
        into.Clear();
        int total = 0;
        foreach (string name in Scalars.Keys)
        {
            if (name.IndexOf(part, StringComparison.OrdinalIgnoreCase) < 0) continue;
            if (total++ < limit) into.Add(name);
        }
        return total;
    }

    // The value in force, laws included, and whether SetLive accepts the rule.
    public bool TryRead(string name, out object value, out bool live)
    {
        value = null;
        live = false;
        if (!Scalars.TryGetValue(name, out FieldInfo field)) return false;
        value = field.GetValue(this);
        live = lawBase != null && field.FieldType == typeof(float);
        return true;
    }

    public RuleEdit SetLive(string name, float value, out float applied)
    {
        applied = 0f;
        if (!Scalars.TryGetValue(name, out FieldInfo field)) return RuleEdit.Unknown;
        if (lawBase == null || field.FieldType != typeof(float)) return RuleEdit.NotLive;

        liveOriginals ??= new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        if (!liveOriginals.TryGetValue(field.Name, out float original)) original = (float)field.GetValue(lawBase);
        if (!math.isfinite(value) || (value < 0f && original >= 0f) || math.abs(value) > LiveRangeFactor * math.max(math.abs(original), 1f))
            return RuleEdit.OutOfRange;

        liveOriginals[field.Name] = original;
        WriteLive(field, value);
        applied = (float)field.GetValue(this);
        return RuleEdit.Ok;
    }

    public int ResetLive()
    {
        if (liveOriginals == null) return 0;
        foreach (var pair in liveOriginals) WriteLive(Scalars[pair.Key], pair.Value);
        int count = liveOriginals.Count;
        liveOriginals.Clear();
        return count;
    }

    private void WriteLive(FieldInfo field, float value)
    {
        if (!lawBase.isVariant)
        {
            lawBase = Instantiate(lawBase);
            lawBase.isVariant = true;
        }

        field.SetValue(lawBase, value);
        lawBase.OnValidate();
        field.SetValue(this, field.GetValue(lawBase));
        OnValidate();
        // The multipliers stay zero until the first law is applied.
        if (lawMultipliers[0] > 0f) ApplyLaws(lawMultipliers);
    }
}
#endif
