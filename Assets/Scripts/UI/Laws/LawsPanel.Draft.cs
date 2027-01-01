using System;
using System.Collections.Generic;
using UnityEngine.UIElements;
using TheRavine.EntitySystem.AI.Codex;
using static TheRavine.UI.Laws.LawsView;

namespace TheRavine.UI.Laws
{
    public sealed partial class LawsPanel
    {
        private sealed class DraftRow
        {
            public int Axis = -1;
            public string Percent = "0";
            public Label Note;
            public TextField Input;
        }

        private readonly List<DraftRow> draft = new();
        private readonly float[] delta = new float[CodexReading.Axes];
        private string draftError;
        private Label budget, directions;
        private bool Dirty => draft.Count > 1 || draft.Count == 1 && (draft[0].Axis >= 0 || draft[0].Percent != "0");

        private void StartDraft()
        {
            if (here.Draft || view == null || Player.LawsPending) return;
            Remember();
            if (draft.Count == 0) draft.Add(new DraftRow());
            Go(new Location { Draft = true, Detail = true, World = here.World, Axis = here.Axis, Law = here.Law });
        }

        private void BuildDraft()
        {
            var top = Box("ui-row", detail);
            UiKit.TextKey(top, "laws.draft", "laws-heading").AddToClassList("ui-grow");
            UiKit.PressKey(top, "laws.reset", () =>
            {
                if (!Dirty) return;
                AskDiscard(() =>
                {
                    draft.Clear();
                    draft.Add(new DraftRow());
                    Rebuild(false);
                });
            });
            foreach (var row in draft) DraftLine(row);
            if (draft.Count < view.MaxAxes)
                UiKit.PressKey(detail, "laws.add", () =>
                {
                    Invalidate();
                    draft.Add(new DraftRow());
                    Rebuild(false);
                    var last = draft[^1].Input;
                    last.schedule.Execute(() => detail.ScrollTo(last));
                });
            budget = UiKit.Text(detail, "", "laws-title");
            directions = Copy("");
            Copy(Loc.Get("laws.trade"));
            updateDetail.Add(ValidateDraft);
        }

        private void DraftLine(DraftRow row)
        {
            var line = Box("ui-row", detail);
            var pick = UiKit.Add(line, new Button { text = row.Axis < 0 ? Loc.Get("laws.pick") : Caption(row.Axis),
                enableRichText = false }, "button");
            pick.AddToClassList("laws-picker");
            var picker = Box("laws-options", detail);
            var find = UiKit.Input(picker, 48);
            find.textEdition.placeholder = Loc.Get("laws.find");
            var options = Box("laws-options", picker);
            void Filter()
            {
                options.Clear();
                for (int i = 0; i < CodexReading.Axes; i++)
                {
                    int k = i;
                    if (!MatchesAxis(k, find.value?.Trim() ?? "") || draft.Exists(other => other != row && other.Axis == k)) continue;
                    UiKit.Press(options, Caption(k), () =>
                    {
                        Invalidate();
                        if (row.Axis != k) row.Percent = "0";
                        row.Axis = k;
                        Rebuild(false);
                        row.Input.Focus();
                    });
                }
                if (options.childCount == 0) UiKit.TextKey(options, "laws.noMatches");
            }
            bool open = row.Axis < 0;
            Show(picker, open);
            if (open) Filter();
            pick.clicked += () =>
            {
                Invalidate();
                open = !open;
                Show(picker, open);
                if (open) { Filter(); find.Focus(); }
            };
            find.RegisterValueChangedCallback(_ => { Invalidate(); Filter(); });
            void Adjust(int direction)
            {
                if (row.Axis < 0) return;
                Number(row.Percent, out float value);
                double low = 100 * Relative(Lower(view, row.Axis));
                double high = 100 * Relative(Upper(view, row.Axis));
                if (!(high > low)) return;
                float step = Step(high - low);
                double adjusted = Math.Round(value / step + direction) * step;
                row.Input.value = Math.Clamp(adjusted, low, high).ToString("G10", System.Globalization.CultureInfo.InvariantCulture)
                    .Replace('.', Loc.Current == "en" ? '.' : ',');
            }
            UiKit.Press(line, "−", () => Adjust(-1)).SetEnabled(row.Axis >= 0);
            row.Input = Field(line, row.Percent, value => row.Percent = value);
            row.Input.SetEnabled(row.Axis >= 0);
            UiKit.Text(line, "%");
            UiKit.Press(line, "+", () => Adjust(1)).SetEnabled(row.Axis >= 0);
            UiKit.PressKey(line, "laws.zero", () => row.Input.value = "0");
            UiKit.PressKey(line, "laws.remove", () =>
            {
                Invalidate();
                draft.Remove(row);
                if (draft.Count == 0) draft.Add(new DraftRow());
                Rebuild(false);
            });
            row.Note = Copy("");
        }

        private void ValidateDraft()
        {
            draftError = null;
            Array.Clear(delta, 0, delta.Length);
            foreach (var row in draft)
            {
                int k = row.Axis;
                float d = 0;
                var reason = k < 0 ? CodexError.BadAxis : ParseDelta(row.Percent, view, k, out d);
                string text = k < 0 ? "" : Measured(k) + "   ·   " +
                    Loc.Format("laws.range", Bound(Lower(view, k)), Bound(Upper(view, k)));
                if (reason == CodexError.None) delta[k] = d;
                else
                {
                    draftError ??= Error(reason);
                    text += "   " + Error(reason);
                }
                Set(row.Note, text);
                row.Input.EnableInClassList("laws-danger", reason != CodexError.None && row.Percent != "0");
            }
            float cost = CodexMath.Cost(delta, view.Prices);
            bool over = cost > view.Budget || !float.IsFinite(cost);
            if (over) draftError ??= Error(CodexError.Inadmissible);
            if (draft.Count > view.MaxAxes) draftError = Error(CodexError.TooManyAxes);
            Set(budget, Loc.Format("laws.budget", Exact(cost), Exact(view.Budget)));
            budget.EnableInClassList("laws-error", over);
            Set(directions, Summary(delta, CodexReading.Axes));
            propose.text = Loc.Get(Dirty ? "laws.resume" : "laws.propose");
        }
    }
}
