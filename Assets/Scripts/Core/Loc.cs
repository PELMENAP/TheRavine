using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

public static class Loc
{
    public static readonly string[] Available = { "ru", "en", "ru++", "es", "zh-Hans" };
    public static readonly string[] Names = { "Русский", "English", "Русский++", "Español", "简体中文" };
    public static string Current { get; private set; }
    public static event Action Changed;

    private static int revision;
    private static Dictionary<string, string> english, russian, dialect, active;
    private static Dictionary<string, string>[] loaded;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset()
    {
        revision++;
        Current = null;
        english = russian = dialect = active = null;
        loaded = null;
        Changed = null;
    }

    // Derived arrays stay stable between language changes, including ref readonly access.
    public sealed class Cache<T> where T : class
    {
        private readonly Func<T> build;
        private int builtAt;
        private T value;

        public Cache(Func<T> build) => this.build = build;

        public T Value
        {
            get
            {
                if (value == null || builtAt != revision)
                {
                    value = build();
                    builtAt = revision;
                }
                return value;
            }
        }
    }

    public static void Init(string savedCode) =>
        Set(Array.IndexOf(Available, savedCode) >= 0 ? savedCode :
            Application.systemLanguage switch
            {
                SystemLanguage.Russian => "ru",
                SystemLanguage.Spanish => "es",
                SystemLanguage.Chinese or SystemLanguage.ChineseSimplified => "zh-Hans",
                _ => "en"
            });

    public static void Set(string code)
    {
        int index = Array.IndexOf(Available, code);
        if (index < 0) return;
        loaded ??= new Dictionary<string, string>[Available.Length];
        if (code == Current && english != null &&
            (code == "en" || (code == "ru++" ? russian != null && dialect != null : active != null))) return;
        english ??= Load("en");
        if (code == "en")
        {
            active = null;
        }
        else if (code == "ru" || code == "ru++")
        {
            if (russian == null)
            {
                russian = Load("ru");
                RestoreTrailingSpaces(russian, english);
            }
            if (code == "ru++" && dialect == null)
            {
                dialect = Load("ru++");
                RestoreTrailingSpaces(dialect, english);
            }
            active = russian;
        }
        else
        {
            if (loaded[index] == null)
            {
                loaded[index] = Load(code);
                RestoreTrailingSpaces(loaded[index], english);
            }
            active = loaded[index];
        }
        Current = code;
        revision++;
        Changed?.Invoke();
    }

    private static Dictionary<string, string> Load(string code)
    {
        string path = "Localization/" + code;
        var asset = Resources.Load<TextAsset>(path);
        if (asset != null)
        {
            var table = Parse(asset.text);
            if (table.Count > 0) return table;
        }
        Debug.LogError($"[Loc] Missing or empty TextAsset at Assets/Resources/{path}.txt");
        return null;
    }

    public static Dictionary<string, string> Parse(string source)
    {
        var table = new Dictionary<string, string>(StringComparer.Ordinal);
        using var reader = new StringReader(source.TrimStart('\uFEFF'));
        var value = new StringBuilder();
        while (reader.ReadLine() is string line)
        {
            if (string.IsNullOrWhiteSpace(line) || line[0] == '#') continue;
            int tab = line.IndexOf('\t');
            if (tab <= 0 || tab == line.Length - 1 || tab != line.LastIndexOf('\t') ||
                char.IsWhiteSpace(line[0]) || char.IsWhiteSpace(line[tab - 1])) throw new FormatException(line);
            value.Clear();
            for (int i = tab + 1; i < line.Length; i++)
            {
                if (line[i] != '\\') value.Append(line[i]);
                else
                {
                    if (++i == line.Length) throw new FormatException(line);
                    value.Append(line[i] switch
                    {
                        'n' => '\n', 't' => '\t', '\\' => '\\', _ => throw new FormatException(line)
                    });
                }
            }
            table.Add(line.Substring(0, tab), value.ToString());
        }
        return table;
    }

    // Restores trailing spaces stripped by editors on save, matching the reference table.
    public static void RestoreTrailingSpaces(Dictionary<string, string> table, Dictionary<string, string> reference)
    {
        if (table == null || reference == null) return;
        List<KeyValuePair<string, string>> updates = null;
        foreach (var pair in table)
        {
            if (!reference.TryGetValue(pair.Key, out var refValue) || refValue.Length == 0 || refValue[refValue.Length - 1] != ' ') continue;
            int refTrailing = TrailingSpaces(refValue);
            int curTrailing = TrailingSpaces(pair.Value);
            if (curTrailing >= refTrailing) continue;
            updates ??= new List<KeyValuePair<string, string>>();
            updates.Add(new KeyValuePair<string, string>(pair.Key, pair.Value + new string(' ', refTrailing - curTrailing)));
        }
        if (updates == null) return;
        for (int i = 0; i < updates.Count; i++) table[updates[i].Key] = updates[i].Value;
    }

    private static int TrailingSpaces(string text)
    {
        int count = 0;
        for (int i = text.Length - 1; i >= 0 && text[i] == ' '; i--) count++;
        return count;
    }

    public static string Get(string key) =>
        Resolve(key, Current == "ru++" ? dialect : null, active, english);

    public static bool Contains(string key) =>
        Contains(key, Current == "ru++" ? dialect : null, active, english);

    public static bool Contains(string key, Dictionary<string, string> overlay,
        Dictionary<string, string> primary, Dictionary<string, string> fallback)
    {
        if (key == null) return false;
        return overlay != null && overlay.ContainsKey(key) ||
               primary != null && primary.ContainsKey(key) ||
               fallback != null && fallback.ContainsKey(key);
    }

    public static string Resolve(string key, Dictionary<string, string> overlay,
        Dictionary<string, string> primary, Dictionary<string, string> fallback)
    {
        if (key == null) return null;
        if (overlay != null && overlay.TryGetValue(key, out var value)) return value;
        if (primary != null && primary.TryGetValue(key, out value)) return value;
        return fallback != null && fallback.TryGetValue(key, out value) ? value : key;
    }

    public static string Format(string key, object arg0) =>
        string.Format(CultureInfo.InvariantCulture, Get(key), arg0);
    public static string Format(string key, object arg0, object arg1) =>
        string.Format(CultureInfo.InvariantCulture, Get(key), arg0, arg1);
    public static string Format(string key, object arg0, object arg1, object arg2) =>
        string.Format(CultureInfo.InvariantCulture, Get(key), arg0, arg1, arg2);
    public static string Format(string key, params object[] args) =>
        string.Format(CultureInfo.InvariantCulture, Get(key), args);

    public static string Plural(string keyBase, int count)
    {
        long n = Math.Abs((long)count);
        string form = Current switch
        {
            "ru" or "ru++" =>
                n % 10 == 1 && n % 100 != 11 ? ".one" :
                n % 10 is >= 2 and <= 4 && (n % 100 < 12 || n % 100 > 14) ? ".few" : ".many",
            "zh-Hans" => ".other",
            _ => n == 1 ? ".one" : ".other",
        };
        return Get(keyBase + form);
    }

    public static void Bind(TextElement element, string key)
    {
        element.enableRichText = false;
        Watch(element, () => UiKit.Set(element, Get(key)));
    }

    public static void Watch(VisualElement owner, Action refresh)
    {
        refresh();
        if (owner.panel != null) Changed += refresh;
        owner.RegisterCallback<AttachToPanelEvent>(_ =>
        {
            Changed -= refresh;
            Changed += refresh;
            refresh();
        });
        owner.RegisterCallback<DetachFromPanelEvent>(_ => Changed -= refresh);
    }
}
