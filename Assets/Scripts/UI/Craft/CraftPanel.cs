using System;
using UnityEngine;
using UnityEngine.UIElements;

using TheRavine.Base;

namespace TheRavine.Inventory
{
    // The mix of the craft cells axis by axis, the last attempt and the choice of surroundings, beside the cells. Hidden, it runs nothing.
    public sealed class CraftPanel : MonoBehaviour
    {
        private const int RefreshMs = 250;
        private const int AmbientCount = (int)CraftAmbient.Frost + 1;
        private const int Unset = -2;
        private const string SelectedClass = "button--selected";

        private readonly Row[] _rows = new Row[MaterialVector.Axes];
        private readonly Button[] _ambients = new Button[AmbientCount];
        private readonly int[] _strengths = new int[AmbientCount];
        private VisualElement _box, _choices, _axes, _readout;
        private Button _details;
        private bool _hasMix, _expanded;
        private Label _hint, _diagnosis, _back;
        private Line _expected, _last;
        private IVisualElementScheduledItem _refresh;
        private int _revision = -1;
        private int _hintKey = Unset, _expectedKey = Unset, _chosenKey = Unset;

        public bool IsShown { get; private set; }

        // refresh is called only while the panel is shown.
        public static CraftPanel Create(Action refresh, Action<CraftAmbient> choose, VisualElement parent)
        {
            var panel = new GameObject("CraftPanel").AddComponent<CraftPanel>();
            panel.Open(refresh, choose, parent);
            return panel;
        }

        private void Open(Action refresh, Action<CraftAmbient> choose, VisualElement parent)
        {
            _box = NewBox("craft", parent);

            VisualElement body = NewBox("craft-body", _box);

            VisualElement words = NewBox("craft-words", body);
            _hint = UiStyle.Reading(NewLabel("craft-hint", words));
            _expected = new Line("craft.forecast", words);
            _last = new Line("craft.result", words);
            _diagnosis = NewLabel("craft-note", words);
            _back = NewLabel("craft-note", words);
            Show(_diagnosis, false);
            Show(_back, false);

            _choices = NewBox("craft-choices", _box);
            Loc.Bind(NewLabel("craft-caption", _choices), "craft.conditions");
            for (int i = 0; i < _ambients.Length; i++)
            {
                var ambient = (CraftAmbient)i;
                var button = new Button(() => choose(ambient)) { text = CraftView.AmbientText(ambient, 0), enableRichText = false };
                button.AddToClassList("button");
                button.AddToClassList("craft-choice");
                _choices.Add(button);
                _ambients[i] = button;
                _strengths[i] = Unset;
            }

            _readout = parent;
            _details = UiKit.Press(_box, Loc.Get("craft.show_ingredients"), () => Expand(!_expanded));
            _axes = NewBox("craft-axes", _box);
            for (int i = 0; i < _rows.Length; i++) _rows[i] = new Row(i, _axes);
            Show(_details, false);
            Show(_axes, false);

            Loc.Watch(_details, () =>
            {
                _details.text = Loc.Get(_expanded ? "craft.hide_ingredients" : "craft.show_ingredients");
                _hintKey = _expectedKey = Unset;
                Array.Fill(_strengths, Unset);
            });
            _refresh = _box.schedule.Execute(refresh).Every(RefreshMs);
            _refresh.Pause();
            Show(_box, false);
        }

        private void Expand(bool expanded)
        {
            if (_expanded == expanded) return;
            _expanded = expanded;
            _readout.EnableInClassList("inventory-readout--expanded", expanded);
            _details.text = expanded ? Loc.Get("craft.hide_ingredients") : Loc.Get("craft.show_ingredients");
            Show(_axes, expanded);
        }

        public void Close()
        {
            Hide();
            _box.RemoveFromHierarchy();
            Destroy(gameObject);
        }

        public void Hide()
        {
            if (!IsShown) return;
            IsShown = false;
            Expand(false);
            _refresh.Pause();
            Show(_box, false);
        }

        public void Show()
        {
            ApplyLook();
            if (IsShown) return;
            IsShown = true;
            Show(_box, true);
            _refresh.Resume();
        }

        // refusal is the answer to the last request while it still stands; title is the name of the known recipe.
        public void SetReading(in CraftReading reading, CraftCatalog catalog, CraftRefusal refusal, string title)
        {
            if (_hasMix != reading.HasMix)
            {
                _hasMix = reading.HasMix;
                Show(_details, _hasMix);
                if (!_hasMix) Expand(false);
            }
            for (int i = 0; i < _rows.Length; i++)
                _rows[i].Apply(reading.HasMix && catalog.Weighs(i), CraftView.Hundredths(reading.Mix[i]), CraftView.TargetOf(in reading, catalog, i));

            CraftRefusal hint = refusal != CraftRefusal.None ? refusal : reading.Lack;
            if ((int)hint != _hintKey)
            {
                _hintKey = (int)hint;
                Show(_hint, hint != CraftRefusal.None);
                if (hint != CraftRefusal.None) _hint.text = HudText.CraftRefusalText(hint);
            }

            int expected = reading.Known ? reading.Expected.Number << 16 | reading.Expected.Units << 8 | reading.Expected.Match : CraftReading.NoRecipe;
            if (expected == _expectedKey) return;
            _expectedKey = expected;
            if (reading.Known) _expected.Set(CraftView.ExpectedName(in reading.Expected, title, in SimulationRules.Frame), CraftView.Percent(reading.Expected.Match));
            else _expected.Hide();
        }

        public void SetResult(in CraftOutcome outcome, string title, int back, int put)
        {
            ref readonly var r = ref SimulationRules.Frame;
            _last.Set(HudText.CraftHead(in outcome, title, in r), CraftView.Percent(outcome.Match));
            SetNote(_diagnosis, CraftView.Diagnosis(in outcome, in r));
            SetNote(_back, CraftView.Back(in outcome, back, put));
        }

        // Only what is there can be chosen; with nothing there the row takes no room.
        public void SetSurroundings(CraftSurroundings present, CraftAmbient chosen, bool open)
        {
            bool any = false;
            for (int i = 1; i < _ambients.Length; i++)
            {
                var ambient = (CraftAmbient)i;
                int percent = CraftView.StrengthPercent(present.Of(ambient));
                any |= percent > 0;
                if (percent == _strengths[i]) continue;
                _strengths[i] = percent;
                Show(_ambients[i], percent > 0);
                _ambients[i].text = CraftView.AmbientText(ambient, percent);
            }

            int key = (int)chosen << 2 | (open ? 2 : 0) | (any ? 1 : 0);
            if (key == _chosenKey) return;
            _chosenKey = key;
            Show(_choices, any);
            for (int i = 0; i < _ambients.Length; i++)
            {
                _ambients[i].EnableInClassList(SelectedClass, i == (int)chosen);
                _ambients[i].SetEnabled(open);
            }
        }

        private void ApplyLook()
        {
            UiElementState state = UiElements.State;
            if (_revision == state.Revision) return;
            _revision = state.Revision;
            UiLook look = state.Look(UiElement.CraftReadout);
            _box.style.opacity = look.Opacity;
            _box.style.scale = new Scale(new Vector3(look.Scale, look.Scale, 1f));
        }

        private static void SetNote(Label label, string text)
        {
            label.text = text;
            Show(label, text.Length > 0);
        }

        private static void Show(VisualElement element, bool shown) => element.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;

        private static VisualElement NewBox(string style, VisualElement parent)
        {
            var box = new VisualElement { pickingMode = PickingMode.Ignore };
            box.AddToClassList(style);
            parent.Add(box);
            return box;
        }

        private static Label NewLabel(string style, VisualElement parent)
        {
            var label = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
            label.AddToClassList(style);
            parent.Add(label);
            return label;
        }

        // Caption, name and match in one line.
        private sealed class Line
        {
            private readonly VisualElement _root;
            private readonly Label _name, _match;

            public Line(string caption, VisualElement parent)
            {
                _root = NewBox("craft-line", parent);
                Loc.Bind(NewLabel("craft-caption", _root), caption);
                _name = NewLabel("craft-name", _root);
                _match = NewLabel("craft-match", _root);
                Hide();
            }

            public void Set(string name, string match)
            {
                _name.text = name;
                _match.text = match;
                Show(_root, true);
            }

            public void Hide() => Show(_root, false);
        }

        private sealed class Row
        {
            private readonly VisualElement _root, _fill, _tick;
            private readonly Label _value;
            private bool _shown = true;
            private int _mix = Unset, _target = Unset;

            public Row(int axis, VisualElement parent)
            {
                _root = NewBox("craft-axis", parent);
                var caption = NewLabel("craft-axis__name", _root);
                Loc.Watch(caption, () => UiKit.Set(caption, CraftView.AxisName(axis)));
                VisualElement track = NewBox("craft-axis__track", _root);
                _fill = NewBox("craft-axis__fill", track);
                _fill.style.transformOrigin = new TransformOrigin(Length.Percent(0f), Length.Percent(50f));
                _tick = NewBox("craft-axis__tick", track);
                _value = NewLabel("craft-axis__value", _root);
            }

            public void Apply(bool shown, int mix, int target)
            {
                if (shown != _shown)
                {
                    _shown = shown;
                    Show(_root, shown);
                }
                if (!shown) return;
                if (mix != _mix)
                {
                    _mix = mix;
                    _fill.style.scale = new Scale(new Vector3(mix * 0.01f, 1f, 1f));
                    _value.text = CraftView.Value(mix);
                }
                if (target == _target) return;
                _target = target;
                Show(_tick, target != CraftView.NoTarget);
                if (target != CraftView.NoTarget) _tick.style.left = Length.Percent(target);
            }
        }
    }
}
