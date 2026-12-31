using System;
using UnityEngine;
using UnityEngine.UIElements;
using TheRavine.EntitySystem.AI.Codex;
using static TheRavine.UI.Laws.LawsView;

namespace TheRavine.UI.Laws
{
    public sealed partial class LawsPanel
    {
        private LawRecord SelectedLaw => view.Laws[view.IndexOf(here.Law)];
        private bool listWorld;

        private void UpdateRows(bool force)
        {
            if (view == null) return;
            laws.EnableInClassList(SelectedClass, !here.World);
            world.EnableInClassList(SelectedClass, here.World);
            Show(search, !here.World && (view.Laws.Length >= searchThreshold || !string.IsNullOrEmpty(search.value) ||
                search.panel?.focusController?.focusedElement == search));
            Show(filter, here.World);
            filter.text = Loc.Get(changedOnly ? "laws.showAll" : "laws.changed");
            keys.Clear();
            if (here.World)
            {
                for (int k = 0; k < CodexReading.Axes; k++)
                    if (!changedOnly || view.Effective[k] != 1) keys.Add(k);
            }
            else
            {
                string query = search.value?.Trim() ?? "";
                foreach (var law in view.Laws)
                    if (Matches(law, query)) keys.Add(law.Id);
            }
            bool replace = force || here.World != listWorld || keys.Count != visible.Count;
            for (int i = 0; !replace && i < keys.Count; i++) replace = keys[i] != visible[i];
            if (replace)
            {
                visible.Clear();
                visible.AddRange(keys);
                listWorld = here.World;
                rows.Clear();
                updateList.Clear();
                list.Clear();
                foreach (int key in keys)
                {
                    bool axis = here.World;
                    var row = Row(list, () => Select(key, axis, false));
                    rows.Add(key, row);
                    var line = Box("ui-row", row);
                    line.pickingMode = PickingMode.Ignore;
                    var title = UiKit.Text(line, "", "laws-title");
                    title.AddToClassList("laws-flex");
                    var number = UiKit.Text(line, "", "laws-number");
                    if (axis)
                    {
                        Set(title, Caption(key));
                        updateList.Add(() => Set(number, World(view, key)));
                    }
                    else
                    {
                        var law = view.Laws[view.IndexOf(key)];
                        Set(title, Summary(LawRecord.DeltaReadOnly(in law)));
                        UiKit.Text(row, Identity(law), "laws-muted");
                        updateList.Add(() => Set(number, Value(view.Laws[view.IndexOf(key)].Support)));
                    }
                }
                if (keys.Count == 0) UiKit.TextKey(list,
                    !here.World && view.Laws.Length == 0 ? "laws.empty" : "laws.noMatches", "laws-copy");
            }
            foreach (var row in rows) row.Value.EnableInClassList("laws-selected", row.Key == Selection);
            foreach (var update in updateList) update();
        }

        private static string Identity(LawRecord law) => Loc.Format("laws.identity", law.Id, Author(law.Author));

        private static Button Row(VisualElement parent, Action click)
        {
            var row = UiKit.Press(parent, "", click);
            row.AddToClassList("laws-row");
            return row;
        }

        private Label Copy(string text, VisualElement parent = null)
        {
            var label = Sentence(text, "laws-copy");
            label.pickingMode = PickingMode.Ignore;
            (parent ?? detail).Add(label);
            return label;
        }

        private void Live(VisualElement parent, Func<string> read, string style = "laws-copy")
        {
            var label = UiKit.Text(parent, "", style);
            if (style == "laws-copy") UiStyle.Reading(label);
            updateDetail.Add(() =>
            {
                if (parent.style.display.keyword != StyleKeyword.Undefined || parent.style.display.value != DisplayStyle.None)
                    Set(label, read());
            });
        }

        private static string Change(float d) =>
            Loc.Format(d > 0 ? "laws.up" : "laws.down", Direction(d));

        private string Measured(int k)
        {
            string value = Loc.Format("laws.now", World(view, k));
            return view.External[k] == 0 ? value : value + " · " + Loc.Format("laws.external", Direction(view.External[k]));
        }

        private void BuildLaw()
        {
            var law = SelectedLaw;
            UiKit.Text(detail, Identity(law), "laws-muted");
            UiKit.Text(detail, Summary(LawRecord.DeltaReadOnly(in law)), "laws-heading");
            Live(detail, () => Loc.Format("laws.strength", Value(SelectedLaw.Support)), "laws-number");
            Copy(Loc.Get("laws.standalone"));
            var deltas = LawRecord.DeltaReadOnly(in law);
            for (int i = 0; i < CodexReading.Axes; i++)
            {
                int k = i;
                float d = deltas[k];
                if (d == 0) continue;
                var row = Row(detail, () => Select(k, true, true));
                UiKit.Text(row, Caption(k) + "   ›", "laws-title");
                Copy(Explain(k), row);
                var line = Box("ui-row", row);
                line.pickingMode = PickingMode.Ignore;
                UiKit.Text(line, Change(d), "laws-direction");
                Bar(line, d);
                Live(line, () => Measured(k), "laws-number");
            }
            Copy(Loc.Get("laws.together"));
            Calculations();
        }

        private void BuildAxis()
        {
            int k = here.Axis;
            UiKit.Text(detail, Caption(k), "laws-heading");
            Copy(Explain(k));
            Live(detail, () => Loc.Get("laws.base") + "   ·   " + Measured(k) + "  ×" + Exact(view.Effective[k]), "laws-number");
            Bar(detail, 0, k);
            Live(detail, () => Loc.Format("laws.opposition", Value(view.Opposition[k])));
            Copy(Loc.Get("laws.pulls"));
            Calculations();
            UiKit.TextKey(detail, "laws.contributors", "laws-title");
            int count = 0;
            foreach (var law in view.Laws)
            {
                float d = Delta(law, k);
                if (d == 0) continue;
                count++;
                int id = law.Id;
                var row = Row(detail, () => Select(id, false, true));
                UiKit.Text(row, Identity(law) + "   ›", "laws-title");
                Live(row, () => Change(d) + "   ·   " +
                    Loc.Format("laws.supportValue", Value(view.Laws[view.IndexOf(id)].Support)), "laws-number");
            }
            if (count == 0) Copy(Loc.Get(view.Laws.Length == 0 ? "laws.empty" : "laws.noInfluence"));
        }

        private void Bar(VisualElement parent, float delta, int axis = -1)
        {
            float fill = 0;
            var bar = UiKit.Emblem(parent, "laws-bar", c => LawsArt.Bar(c, fill));
            if (axis >= 0) bar.AddToClassList("laws-world-bar");
            updateDetail.Add(() =>
            {
                double relative = axis >= 0 ? (double)view.Effective[axis] - 1 : Relative(delta);
                float next = (float)Math.Clamp(relative / Math.Max(1, Relative(view.Limit)), -1, 1);
                if (fill == next) return;
                fill = next;
                bar.MarkDirtyRepaint();
            });
        }

        private void Calculations()
        {
            var block = new VisualElement();
            UiKit.PressKey(detail, "laws.how", () =>
            {
                here.Math = !here.Math;
                Show(block, here.Math);
                if (here.Math) UpdateValues();
            });
            detail.Add(block);
            Show(block, here.Math);
            Live(block, () => Loc.Format("laws.math", Exact(view.Inertia), Exact(view.Decay), Exact(view.Prune)));
            Live(block, () => Loc.Format("laws.source", Loc.Get(view.Prior ? "laws.prior" : "laws.measured"), view.Samples));
            for (int i = 0; i < CodexReading.Axes; i++)
            {
                int k = i;
                if (here.World ? k != here.Axis : Delta(SelectedLaw, k) == 0) continue;
                Live(block, () =>
                {
                    string line = Loc.Format("laws.values", Axis(k), Exact(view.Prices[k]), Exact(view.Minimum[k]),
                        Exact(view.Maximum[k]), Exact(view.Opposition[k]), Exact(view.Theta[k]),
                        Exact(Mathf.Exp(view.Theta[k])), Exact(view.Effective[k]));
                    if (here.World) return line;
                    float d = Delta(SelectedLaw, k);
                    return line + Loc.Format("laws.request", Exact(d), Exact(Mathf.Exp(d)));
                });
            }
        }
    }
}
