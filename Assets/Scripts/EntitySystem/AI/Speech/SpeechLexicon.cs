using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

[CreateAssetMenu(fileName = "SpeechLexicon", menuName = "Simulation/Speech Lexicon")]
public sealed class SpeechLexicon : ScriptableObject
{
    [Serializable]
    public struct Entry
    {
        public string word;
        [Min(0)] public int token;
    }

    [SerializeField] private Entry[] entries = Array.Empty<Entry>();
    [SerializeField] private string[] tokenLabels = Array.Empty<string>();

    private static SpeechLexicon _default;
    private static readonly string[] DefaultLabels = BuildDefaultLabels();
    private static readonly string[] MeaningCache = new string[SpeechMetrics.MeaningKeys];
    private static readonly string[] ActionLabels = BuildActionLabels();

    private readonly Dictionary<int, string> _utteranceLabels = new();

    public static SpeechLexicon Default
    {
        get
        {
            if (_default == null)
            {
                _default = Resources.Load<SpeechLexicon>("SpeechLexicon");
                if (_default == null) _default = CreateInstance<SpeechLexicon>();
            }
            return _default;
        }
    }

    private static string[] BuildActionLabels()
    {
        var names = Enum.GetNames(typeof(EntityAction));
        var labels = new string[ActionCatalog.Count];
        for (int i = 0; i < labels.Length; i++) labels[i] = i < names.Length ? names[i].ToLowerInvariant() : string.Empty;
        return labels;
    }

    private static string[] BuildDefaultLabels()
    {
        var labels = new string[SimulationRules.SpeechVocab];
        for (int i = 0; i < labels.Length; i++) labels[i] = "t" + i;
        return labels;
    }

    public string TokenLabel(int token)
    {
        if ((uint)token >= (uint)SimulationRules.SpeechVocab) return string.Empty;
        if (tokenLabels != null && token < tokenLabels.Length && !string.IsNullOrEmpty(tokenLabels[token])) return tokenLabels[token];
        return DefaultLabels[token];
    }

    public int Encode(string text, out ushort tokens)
    {
        tokens = 0;
        if (string.IsNullOrEmpty(text)) return 0;

        var span = text.AsSpan();
        int len = 0;
        int start = -1;
        for (int i = 0; i <= span.Length && len < SimulationRules.SpeechLen; i++)
        {
            bool separator = i == span.Length || char.IsWhiteSpace(span[i]) || char.IsPunctuation(span[i]);
            if (!separator)
            {
                if (start < 0) start = i;
                continue;
            }
            if (start < 0) continue;

            if (TryResolve(span.Slice(start, i - start), out int token))
                tokens = Utterance.SetToken(tokens, len++, token);
            start = -1;
        }
        return len;
    }

    private bool TryResolve(ReadOnlySpan<char> word, out int token)
    {
        if (entries != null)
        {
            for (int i = 0; i < entries.Length; i++)
            {
                if (string.IsNullOrEmpty(entries[i].word)) continue;
                if (!word.Equals(entries[i].word.AsSpan(), StringComparison.OrdinalIgnoreCase)) continue;
                token = entries[i].token;
                return (uint)token < (uint)SimulationRules.SpeechVocab;
            }
        }

        token = -1;
        if (word.Length < 2 || (word[0] != 't' && word[0] != 'T')) return false;

        int value = 0;
        for (int i = 1; i < word.Length; i++)
        {
            if (word[i] < '0' || word[i] > '9') return false;
            value = value * 10 + (word[i] - '0');
            if (value >= SimulationRules.SpeechVocab) return false;
        }
        token = value;
        return true;
    }

    public string Label(ushort tokens, int len)
    {
        int key = tokens | (len << 16);
        if (_utteranceLabels.TryGetValue(key, out var cached)) return cached;

        var sb = new StringBuilder();
        for (int i = 0; i < len; i++)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(TokenLabel((tokens >> (i * SimulationRules.SpeechTokenBits)) & (SimulationRules.SpeechVocab - 1)));
        }
        var label = sb.ToString();
        _utteranceLabels[key] = label;
        return label;
    }

    public static string Meaning(int colony, int token) => MeaningText(SpeechMetrics.Meaning(colony, token));

    public static string MeaningText(int key)
    {
        if (key <= 0 || key >= MeaningCache.Length) return string.Empty;

        var cached = MeaningCache[key];
        if (cached != null) return cached;

        var sb = new StringBuilder();
        int mask = SpeechMetrics.MeaningContextMask(key);
        for (int b = 0; b < SimulationRules.SpeechContextBits; b++)
        {
            if ((mask & (1 << b)) == 0) continue;
            if (sb.Length > 0) sb.Append('+');
            sb.Append(SpeechMetrics.ContextNames[b]);
        }
        int action = SpeechMetrics.MeaningAction(key);
        if (action >= 0 && action < ActionLabels.Length)
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append('>').Append(ActionLabels[action]);
        }
        cached = sb.ToString();
        MeaningCache[key] = cached;
        return cached;
    }

    public int AppendWorldLabel(StringBuilder sb, int colony, ushort tokens, int len, int maxChars)
    {
        sb.Clear();
        len = Math.Min(len, SimulationRules.SpeechLen);
        for (int i = 0; i < len; i++)
        {
            if (i > 0) sb.Append(' ');
            AppendPlain(sb, TokenLabel((tokens >> (i * SimulationRules.SpeechTokenBits)) & (SimulationRules.SpeechVocab - 1)));
        }

        int shown = 0;
        int previous = 0;
        for (int i = 0; i < len; i++)
        {
            int key = SpeechMetrics.Meaning(colony, (tokens >> (i * SimulationRules.SpeechTokenBits)) & (SimulationRules.SpeechVocab - 1));
            if (key == 0 || key == previous) continue;
            previous = key;
            sb.Append(shown++ == 0 ? " : " : " / ");
            AppendPlain(sb, MeaningText(key));
        }

        if (sb.Length > maxChars) sb.Length = Math.Max(maxChars, 0);
        return sb.Length;
    }

    private static void AppendPlain(StringBuilder sb, string text)
    {
        for (int i = 0; i < text.Length; i++)
            sb.Append(char.IsControl(text[i]) ? ' ' : text[i]);
    }
}
