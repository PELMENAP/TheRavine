using System;
using UnityEngine;
using UnityEngine.UIElements;

using TheRavine.Base;

namespace TheRavine.Inventory
{
    // The mix of the craft cells axis by axis, the last attempt and the choice of surroundings, above the cells. Hidden, it runs nothing.
    public sealed class CraftPanel : MonoBehaviour
    {
        private const int RefreshMs = 250;
        private const int PanelSortingOrder = 10;
        private const int AmbientCount = (int)CraftAmbient.Frost + 1;
        private const int Unset = -2;
        private const string SelectedClass = "button--selected";

        [SerializeField] private PanelSettings panelSettings;

        private static readonly Vector3[] Corners = new Vector3[4];

        private PanelSettings _fallbackSettings;
        private ThemeStyleSheet _fallbackTheme;
        private readonly Row[] _rows = new Row[MaterialVector.Axes];
        private readonly Button[] _ambients = new Button[AmbientCount];
        private readonly int[] _strengths = new int[AmbientCount];
        private VisualElement _box, _choices;
        private Label _hint, _diagnosis, _back;
        private Line _expected, _last;
        private IVisualElementScheduledItem _refresh;
        private Vector2 _place;
        private int _revision = -1;
        private int _hintKey = Unset, _expectedKey = Unset, _chosenKey = Unset;

        public bool IsShown { get; private set; }

        // refresh is called only while the panel is shown.
        public static CraftPanel Create(Action refresh, Action<CraftAmbient> choose)
        {
            var created = new GameObject("CraftPanel");
            created.SetActive(false);
            var panel = created.AddComponent<CraftPanel>();
            panel.Open(refresh, choose);
            return panel;
        }

        private void Open(Action refresh, Action<CraftAmbient> choose)
        {
            var document = gameObject.AddComponent<UIDocument>();
            if (panelSettings == null) panelSettings = _fallbackSettings = UiStyle.CreateSettings(PanelSortingOrder, out _fallbackTheme);
            document.panelSettings = panelSettings;
            gameObject.SetActive(true);

            VisualElement root = document.rootVisualElement;
            UiStyle.Apply(root, "Window", "Craft");
            root.pickingMode = PickingMode.Ignore;
            _box = NewBox("craft", root);
            _box.style.translate = new Translate(Length.Percent(-50f), 0f);
            _box.style.transformOrigin = new TransformOrigin(Length.Percent(50f), Length.Percent(100f));

            VisualElement body = NewBox("craft-body", _box);
            VisualElement axes = NewBox("craft-axes", body);
            for (int i = 0; i < _rows.Length; i++) _rows[i] = new Row(CraftView.AxisName(i), axes);

            VisualElement words = NewBox("craft-words", body);
            _hint = UiStyle.Reading(NewLabel("craft-hint", words));
            _expected = new Line("Expected", words);
            _last = new Line("Last", words);
            _diagnosis = NewLabel("craft-note", words);
            _back = NewLabel("craft-note", words);
            Show(_diagnosis, false);
            Show(_back, false);

            _choices = NewBox("craft-choices", _box);
            NewLabel("craft-caption", _choices).text = "Work at";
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

            _refresh = _box.schedule.Execute(refresh).Every(RefreshMs);
            _refresh.Pause();
            Show(_box, false);
        }

        public void Close()
        {
            Hide();
            gameObject.SetActive(false);
            Destroy(gameObject);
        }

        public void Hide()
        {
            if (!IsShown) return;
            IsShown = false;
            _refresh.Pause();
            Show(_box, false);
        }

        public void Show(RectTransform cells)
        {
            ApplyLook();
            Place(cells);
            if (IsShown) return;
            IsShown = true;
            Show(_box, true);
            _refresh.Resume();
        }

        // refusal is the answer to the last request while it still stands; title is the name of the known recipe.
        public void SetReading(in CraftReading reading, CraftCatalog catalog, CraftRefusal refusal, string title)
        {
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

        // The cells are on an overlay canvas, so their corners are pixels; as shares of the screen they need no scale of this panel.
        private void Place(RectTransform cells)
        {
            if (cells == null || Screen.width <= 0 || Screen.height <= 0) return;
            cells.GetWorldCorners(Corners);
            var place = new Vector2(50f * (Corners[1].x + Corners[2].x) / Screen.width, 100f * Corners[1].y / Screen.height);
            if (place == _place) return;
            _place = place;
            _box.style.left = Length.Percent(place.x);
            _box.style.bottom = Length.Percent(place.y);
        }

        private void OnDestroy()
        {
            if (_fallbackSettings != null) Destroy(_fallbackSettings);
            if (_fallbackTheme != null) Destroy(_fallbackTheme);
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
                NewLabel("craft-caption", _root).text = caption;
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

            public Row(string name, VisualElement parent)
            {
                _root = NewBox("craft-axis", parent);
                NewLabel("craft-axis__name", _root).text = name;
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
