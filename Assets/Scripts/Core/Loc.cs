using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

public static class Loc
{
    public static readonly string[] Available = { "ru", "en", "ru++" };
    public static readonly string[] Names = { "Русский", "English", "Русский++" };
    public static string Current { get; private set; }
    public static event Action Changed;

    private static int revision;
    private static Dictionary<string, string> english, russian, dialect;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset()
    {
        revision++;
        Current = null;
        english = russian = dialect = null;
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
            Application.systemLanguage == SystemLanguage.Russian ? "ru" : "en");

    public static void Set(string code)
    {
        if (Array.IndexOf(Available, code) < 0) return;
        if (code == Current && english != null && (code == "en" || russian != null) &&
            (code != "ru++" || dialect != null)) return;
        english ??= Load("en");
        if (code != "en") russian ??= Load("ru");
        if (code == "ru++") dialect ??= Load("ru++");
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

    public static string Get(string key) =>
        Resolve(key, Current == "ru++" ? dialect : null, Current == "en" ? null : russian, english);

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
        string form = Current == "en" ? (n == 1 ? ".one" : ".other") :
            n % 10 == 1 && n % 100 != 11 ? ".one" :
            n % 10 is >= 2 and <= 4 && (n % 100 < 12 || n % 100 > 14) ? ".few" : ".many";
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
