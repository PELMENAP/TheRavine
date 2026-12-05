using Unity.Mathematics;

public static class SpeechMetrics
{
    private const int Vocab = SimulationRules.SpeechVocab;
    private const int Bits  = SimulationRules.SpeechContextBits;

    public static readonly string[] ContextNames = { "danger", "food", "carry", "sick", "nest", "breed" };

    private static readonly long[] TokenCounts = new long[Vocab];
    private static readonly long[] Cooc        = new long[Vocab * Bits];
    private static readonly long[] BitOnes     = new long[Bits];
    private static readonly long[] DecodeOnes  = new long[Bits];
    private static readonly MeaningTable[] Meanings = new MeaningTable[ColonyRegistry.MaxColonies];
    private static long _tokenTotal;
    private static long _decodeEvents;
    private static long _decodeBitsCorrect;

    public const int MeaningActionShift = Bits;
    public const int MeaningKeys = (ActionCatalog.Count + 1) << MeaningActionShift;

    private sealed class MeaningTable
    {
        public readonly int[] Samples = new int[Vocab];
        public readonly int[] Context = new int[Vocab * Bits];
        public readonly int[] ContextBase = new int[Bits];
        public readonly int[] ContextMask = new int[Vocab];
        public int ContextBaseTotal;

        public readonly int[] Heard = new int[Vocab];
        public readonly int[] Acted = new int[Vocab * ActionCatalog.Count];
        public readonly int[] ActedBase = new int[ActionCatalog.Count];
        public readonly int[] Action = new int[Vocab];
        public int ActedBaseTotal;

        public void Clear()
        {
            System.Array.Clear(Samples, 0, Samples.Length);
            System.Array.Clear(Context, 0, Context.Length);
            System.Array.Clear(ContextBase, 0, ContextBase.Length);
            System.Array.Clear(ContextMask, 0, ContextMask.Length);
            System.Array.Clear(Heard, 0, Heard.Length);
            System.Array.Clear(Acted, 0, Acted.Length);
            System.Array.Clear(ActedBase, 0, ActedBase.Length);
            System.Array.Clear(Action, 0, Action.Length);
            ContextBaseTotal = 0;
            ActedBaseTotal = 0;
        }
    }

    public static long TokenTotal   => _tokenTotal;
    public static long DecodeEvents => _decodeEvents;

    public static void Reset()
    {
        System.Array.Clear(TokenCounts, 0, TokenCounts.Length);
        System.Array.Clear(Cooc, 0, Cooc.Length);
        System.Array.Clear(BitOnes, 0, BitOnes.Length);
        System.Array.Clear(DecodeOnes, 0, DecodeOnes.Length);
        for (int c = 0; c < Meanings.Length; c++) Meanings[c]?.Clear();
        _tokenTotal = 0;
        _decodeEvents = 0;
        _decodeBitsCorrect = 0;
    }

    public static void RecordEmission(in Utterance u, int colony)
    {
        RecordEmission(in u);
        if (u.IsReflex || u.Speaker < 0 || (uint)colony >= (uint)Meanings.Length) return;

        var table = Meanings[colony] ??= new MeaningTable();
        ref readonly var r = ref SimulationRules.Frame;
        int len = math.min((int)u.Len, SimulationRules.SpeechLen);
        for (int s = 0; s < len; s++)
        {
            int token = u.Token(s);
            table.Samples[token]++;
            table.ContextBaseTotal++;
            for (int b = 0; b < Bits; b++)
            {
                if (((u.Context >> b) & 1) == 0) continue;
                table.Context[token * Bits + b]++;
                table.ContextBase[b]++;
            }
            if (table.Samples[token] >= r.SpeechMeaningWindow) HalveContext(table, token);
            if (table.ContextBaseTotal >= r.SpeechMeaningWindow * Vocab) HalveContextBase(table);
        }
    }

    public static void RecordHeard(in Utterance heard, int action, int colony)
    {
        if (heard.IsReflex || !heard.IsKin || heard.Speaker < 0 || (uint)action >= (uint)ActionCatalog.Count ||
            (uint)colony >= (uint)Meanings.Length) return;

        var table = Meanings[colony] ??= new MeaningTable();
        ref readonly var r = ref SimulationRules.Frame;
        int len = math.min((int)heard.Len, SimulationRules.SpeechLen);
        for (int s = 0; s < len; s++)
        {
            int token = heard.Token(s);
            table.Heard[token]++;
            table.Acted[token * ActionCatalog.Count + action]++;
            table.ActedBase[action]++;
            table.ActedBaseTotal++;
            if (table.Heard[token] >= r.SpeechMeaningWindow) HalveActed(table, token);
            if (table.ActedBaseTotal >= r.SpeechMeaningWindow * Vocab) HalveActedBase(table);
        }
    }

    public static int Meaning(int colony, int token)
    {
        if ((uint)colony >= (uint)Meanings.Length || (uint)token >= (uint)Vocab) return 0;
        var table = Meanings[colony];
        if (table == null) return 0;

        ref readonly var r = ref SimulationRules.Frame;
        int mask = ResolveContext(table, token, in r);
        int action = ResolveAction(table, token, in r);
        table.ContextMask[token] = mask;
        table.Action[token] = action;
        return mask | (action << MeaningActionShift);
    }

    public static int MeaningContextMask(int key) => key & ((1 << MeaningActionShift) - 1);

    public static int MeaningAction(int key) => (key >> MeaningActionShift) - 1;

    private static void HalveContext(MeaningTable table, int token)
    {
        table.Samples[token] >>= 1;
        for (int b = 0; b < Bits; b++) table.Context[token * Bits + b] >>= 1;
    }

    private static void HalveContextBase(MeaningTable table)
    {
        table.ContextBaseTotal >>= 1;
        for (int b = 0; b < Bits; b++) table.ContextBase[b] >>= 1;
    }

    private static void HalveActed(MeaningTable table, int token)
    {
        table.Heard[token] >>= 1;
        for (int a = 0; a < ActionCatalog.Count; a++) table.Acted[token * ActionCatalog.Count + a] >>= 1;
    }

    private static void HalveActedBase(MeaningTable table)
    {
        table.ActedBaseTotal >>= 1;
        for (int a = 0; a < ActionCatalog.Count; a++) table.ActedBase[a] >>= 1;
    }

    private static bool Stands(int count, int samples, int baseCount, int baseTotal, float scale, in SimulationRules.RulesFrame r)
    {
        float share = count / (float)samples;
        float baseline = baseTotal > 0 ? baseCount / (float)baseTotal : 0f;
        return share >= r.SpeechMeaningMinShare * scale && share >= r.SpeechMeaningMinLift * baseline * scale;
    }

    private static int ResolveContext(MeaningTable table, int token, in SimulationRules.RulesFrame r)
    {
        int samples = table.Samples[token];
        if (samples < r.SpeechMeaningMinSamples) return 0;

        int previous = table.ContextMask[token];
        int mask = 0;
        for (int b = 0; b < Bits; b++)
        {
            float scale = ((previous >> b) & 1) != 0 ? r.SpeechMeaningKeep : 1f;
            if (Stands(table.Context[token * Bits + b], samples, table.ContextBase[b], table.ContextBaseTotal, scale, in r))
                mask |= 1 << b;
        }
        return mask;
    }

    private static int ResolveAction(MeaningTable table, int token, in SimulationRules.RulesFrame r)
    {
        int samples = table.Heard[token];
        if (samples < r.SpeechMeaningMinSamples) return 0;

        int row = token * ActionCatalog.Count;
        int best = 0;
        for (int a = 1; a < ActionCatalog.Count; a++)
            if (table.Acted[row + a] > table.Acted[row + best]) best = a;

        int previous = table.Action[token] - 1;
        if (previous >= 0 && previous != best &&
            table.Acted[row + best] <= table.Acted[row + previous] / math.max(r.SpeechMeaningKeep, 1e-3f) &&
            Stands(table.Acted[row + previous], samples, table.ActedBase[previous], table.ActedBaseTotal, r.SpeechMeaningKeep, in r))
            return previous + 1;

        float scale = previous == best ? r.SpeechMeaningKeep : 1f;
        return Stands(table.Acted[row + best], samples, table.ActedBase[best], table.ActedBaseTotal, scale, in r) ? best + 1 : 0;
    }

    public static void RecordEmission(in Utterance u)
    {
        if (u.IsReflex || u.Speaker < 0) return;

        int len = math.min((int)u.Len, SimulationRules.SpeechLen);
        for (int s = 0; s < len; s++)
        {
            int token = u.Token(s);
            TokenCounts[token]++;
            _tokenTotal++;
            for (int b = 0; b < Bits; b++)
            {
                if (((u.Context >> b) & 1) == 0) continue;
                Cooc[token * Bits + b]++;
                BitOnes[b]++;
            }
        }
    }

    public static void RecordDecode(int correctBits, int target)
    {
        _decodeEvents++;
        _decodeBitsCorrect += correctBits;
        for (int b = 0; b < Bits; b++) DecodeOnes[b] += (target >> b) & 1;
    }

    public static float TokenEntropy()
    {
        if (_tokenTotal == 0) return 0f;
        float inv = 1f / _tokenTotal;
        float h = 0f;
        for (int t = 0; t < Vocab; t++)
        {
            float p = TokenCounts[t] * inv;
            if (p > 0f) h -= p * math.log2(p);
        }
        return h;
    }

    public static float MutualInformation(int bit)
    {
        if (_tokenTotal == 0 || (uint)bit >= (uint)Bits) return 0f;
        float inv = 1f / _tokenTotal;
        float p1  = BitOnes[bit] * inv;
        float p0  = 1f - p1;
        float mi  = 0f;
        for (int t = 0; t < Vocab; t++)
        {
            float pt = TokenCounts[t] * inv;
            if (pt <= 0f) continue;
            float j1 = Cooc[t * Bits + bit] * inv;
            float j0 = pt - j1;
            if (j1 > 0f && p1 > 0f) mi += j1 * math.log2(j1 / (pt * p1));
            if (j0 > 0f && p0 > 0f) mi += j0 * math.log2(j0 / (pt * p0));
        }
        return mi;
    }

    public static float MeanMutualInformation()
    {
        float sum = 0f;
        for (int b = 0; b < Bits; b++) sum += MutualInformation(b);
        return sum / Bits;
    }

    public static float DecodeAccuracy()
        => _decodeEvents == 0 ? 0f : (float)_decodeBitsCorrect / (_decodeEvents * Bits);

    public static float DecodeBaseline()
    {
        if (_decodeEvents == 0) return 0f;
        float sum = 0f;
        for (int b = 0; b < Bits; b++)
        {
            float p = (float)DecodeOnes[b] / _decodeEvents;
            sum += math.max(p, 1f - p);
        }
        return sum / Bits;
    }

    public static long TokenCount(int token) => (uint)token < (uint)Vocab ? TokenCounts[token] : 0L;
}
