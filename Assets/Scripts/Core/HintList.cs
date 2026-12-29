using System;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Game/Hint List", fileName = "HintList")]
public class HintList : ScriptableObject
{
    public enum HintCategory
    {
        Irony,
        Philosophy,
        Mechanics,
        Meta
    }

    [Serializable]
    private struct HintGroup
    {
        public HintCategory category;
        public Sprite icon;
    }

    public struct HintResult
    {
        public string Text;
        public Sprite Icon;

        public HintResult(string text, Sprite icon)
        {
            Text = text;
            Icon = icon;
        }
    }

    private static readonly string[] CategoryPrefixes =
    {
        "hint.irony.",
        "hint.philosophy.",
        "hint.mechanics.",
        "hint.meta."
    };

    private static readonly Loc.Cache<string[][]> KeysByCategory = new(BuildKeysByCategory);

    [SerializeField] private HintGroup[] groups;

    public static string GetCategoryPrefix(HintCategory category) =>
        (uint)category < (uint)CategoryPrefixes.Length ? CategoryPrefixes[(int)category] : null;

    private static string[][] BuildKeysByCategory()
    {
        var result = new string[CategoryPrefixes.Length][];
        var list = new List<string>();
        for (int c = 0; c < CategoryPrefixes.Length; c++)
        {
            list.Clear();
            string prefix = CategoryPrefixes[c];
            for (int i = 0; ; i++)
            {
                string key = prefix + i;
                if (!Loc.Contains(key))
                    break;
                list.Add(key);
            }
            result[c] = list.Count == 0 ? Array.Empty<string>() : list.ToArray();
        }
        return result;
    }

    private static string[] GetKeys(HintCategory category)
    {
        int c = (int)category;
        var all = KeysByCategory.Value;
        return (uint)c < (uint)all.Length ? all[c] : Array.Empty<string>();
    }

    public HintResult GetRandom()
    {
        if (groups == null || groups.Length == 0)
            return default;

        int groupIndex = UnityEngine.Random.Range(0, groups.Length);
        var group = groups[groupIndex];

        var keys = GetKeys(group.category);
        if (keys.Length == 0)
            return default;

        int hintIndex = UnityEngine.Random.Range(0, keys.Length);
        return new HintResult(Loc.Get(keys[hintIndex]), group.icon);
    }

    public HintResult GetRandom(HintCategory category)
    {
        if (groups == null)
            return default;

        for (int i = 0; i < groups.Length; i++)
        {
            if (groups[i].category != category)
                continue;

            var keys = GetKeys(category);
            if (keys.Length == 0)
                return default;

            int index = UnityEngine.Random.Range(0, keys.Length);
            return new HintResult(Loc.Get(keys[index]), groups[i].icon);
        }

        return default;
    }

    public HintResult GetRandomNonRepeating(HintCategory category, ref int lastIndex)
    {
        if (groups == null)
            return default;

        for (int i = 0; i < groups.Length; i++)
        {
            if (groups[i].category != category)
                continue;

            var keys = GetKeys(category);
            if (keys.Length == 0)
                return default;

            if (keys.Length == 1)
            {
                lastIndex = 0;
                return new HintResult(Loc.Get(keys[0]), groups[i].icon);
            }

            int index;
            do
            {
                index = UnityEngine.Random.Range(0, keys.Length);
            }
            while (index == lastIndex);

            lastIndex = index;
            return new HintResult(Loc.Get(keys[index]), groups[i].icon);
        }

        return default;
    }
}
