using System;
using System.Globalization;
using TheRavine.EntitySystem.AI.Codex;

namespace TheRavine.UI.Laws
{
    public static class LawsView
    {
        private static readonly string[] Symbols = { "Δ", "√", "◆", "±", "☼", "Ø", "!", "Ψ", "↔", "×", "Σ", "?", "≈", "○" };
        private static CultureInfo Culture => Loc.Current == "en" ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo("ru-RU");
        public static string Axis(int k) => Loc.Get("laws.axis." + (VarianceAxis)k);
        public static string Caption(int k) => Symbols[k] + "  " + Axis(k);
        public static string Explain(int k) => Loc.Get("laws.help." + (VarianceAxis)k);
        public static string Exact(float value) => value.ToString("R", Culture);
        public static string Value(float value) => value.ToString("G5", Culture);
        public static string Signed(double value) => (value > 0 ? "+" : "") + value.ToString("G5", Culture);
        public static string Shift(double fraction) => Signed(100 * fraction) + "%";
        public static double Relative(float d) => Math.Abs(d) < 1e-8 ? d + 0.5 * d * d : Math.Exp(d) - 1;
        public static string Direction(float d) => Shift(Relative(d));
        public static string Bound(float d) => (d > 0 ? "+" : "") + (100 * Relative(d)).ToString("G10", Culture) + "%";
        public static string World(CodexReading view, int k) => Shift((double)view.Effective[k] - 1);
        public static float Delta(LawRecord law, int k) => LawRecord.DeltaReadOnly(in law)[k];

        public static string Author(int author)
        {
            if (CodexAuthor.IsColony(author)) return Loc.Format("laws.colony", CodexAuthor.ColonyOf(author));
            if (!CodexAuthor.IsPlayer(author)) return Loc.Format("laws.creature", author);
            ulong id = CodexAuthor.ClientOf(author);
            string label = Loc.Format("laws.player", id);
            if (!ServiceLocator.Players.TryGetPlayerById(id, out var player)) return label;
            string name = ServiceLocator.Players.GetPlayerDisplayName(player);
            return string.IsNullOrWhiteSpace(name) ? label : label + " · " + UiKit.Limit(name, 32);
        }

        public static string Summary(ReadOnlySpan<float> delta, int leading = 2)
        {
            string result = "";
            int n = 0;
            for (int k = 0; k < CodexReading.Axes; k++)
            {
                if (delta[k] == 0) continue;
                if (++n <= leading)
                    result += (n == 1 ? "" : " · ") + Axis(k) + " " + Direction(delta[k]);
            }
            return n > leading ? result + Loc.Format("laws.more", n - leading) : result;
        }

        public static bool Matches(LawRecord law, string query)
        {
            if (query.Length == 0 || ("#" + law.Id).Contains(query) || ("№" + law.Id).Contains(query) ||
                Author(law.Author).Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
            for (int k = 0; k < CodexReading.Axes; k++)
                if (Delta(law, k) != 0 && MatchesAxis(k, query)) return true;
            return false;
        }

        public static bool MatchesAxis(int k, string query) => Axis(k).Contains(query, StringComparison.OrdinalIgnoreCase) ||
            ((VarianceAxis)k).ToString().Contains(query, StringComparison.OrdinalIgnoreCase);

        public static bool Number(string input, out float value)
        {
            value = 0;
            return input != null && input.Length <= 32 &&
                float.TryParse(input.Replace(',', '.').Replace('−', '-'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                && float.IsFinite(value);
        }

        public static float Lower(CodexReading view, int k) => Math.Max(view.Minimum[k], -view.Limit);
        public static float Upper(CodexReading view, int k) => Math.Min(view.Maximum[k], view.Limit);

        public static CodexError ParseDelta(string input, CodexReading view, int k, out float d)
        {
            d = 0;
            if ((uint)k >= CodexReading.Axes) return CodexError.BadAxis;
            if (input == null || input.Length > 32 || !double.TryParse(input.Replace(',', '.').Replace('−', '-'),
                NumberStyles.Float, CultureInfo.InvariantCulture, out double percent) || !double.IsFinite(percent) || percent <= -100)
                return CodexError.BadValue;
            if (percent == 0) return CodexError.EmptyLaw;
            double fraction = percent / 100d;
            d = (float)(Math.Abs(fraction) < 1e-8 ? fraction : Math.Log(1 + fraction));
            if (!float.IsFinite(d) || d == 0) return CodexError.BadValue;
            return d < Lower(view, k) || d > Upper(view, k) ? CodexError.OutOfBounds : CodexError.None;
        }

        // Two significant places of adjustment relative to the available range.
        public static float Step(double range) => (float)Math.Pow(10, Math.Floor(Math.Log10(range)) - 1);
    }
}
