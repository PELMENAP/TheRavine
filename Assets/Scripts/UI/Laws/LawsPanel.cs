using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using TheRavine.Base;
using TheRavine.EntitySystem.AI.Codex;
using static TheRavine.UI.Laws.LawsView;

namespace TheRavine.UI.Laws
{
    public sealed partial class LawsPanel : WindowPanel
    {
        [SerializeField] private int refreshMilliseconds = 500;
        [SerializeField] private float splitWidth = 850;
        [SerializeField] private int searchThreshold = 7;
        [SerializeField] private int historyLimit = 64;

        protected override HintAction Tab => HintAction.Laws;
        protected override string SheetName => "Laws";
        protected override int RefreshMs => refreshMilliseconds;
        public static void ToggleLocal() => Toggle<LawsPanel>();

        private struct Location
        {
            public bool World, Detail, Draft, Math;
            public int Law, Axis;
            public float ListY, DetailY;
            public string Search;
            public bool ChangedOnly;
        }

        private Location here;
        private readonly Stack<Location> history = new();
        private CodexReading view;
        private WorldCodexService service;
        private int author, previousIndex;
        private bool narrow, changedOnly, discard, stale, solo;
        private string language;
        private bool languageChanged;
        private bool expired;
        private TextField energyInput, moneyInput;
        private VisualElement body, nav, inspector, actions, banner;
        private ScrollView list, detail;
        private TextField search;
        private Button laws, world, filter, back, propose;
        private Label balance, notice;
        private readonly List<int> keys = new(), visible = new();
        private readonly List<Action> updateList = new(), updateDetail = new();
        private readonly Dictionary<int, Button> rows = new();
        private int generation;

        protected override void Build(VisualElement parent)
        {
            body = parent;
            body.AddToClassList("laws");
            var header = Box("ui-row", body);
            UiKit.Emblem(header, "laws-tree", LawsArt.Tree);
            UiKit.TextKey(header, "laws.heading", "laws-heading").AddToClassList("ui-grow");
            balance = UiKit.Text(header, "", "laws-number");
            propose = UiKit.Press(header, "", StartDraft);
            banner = Box("ui-row", body);
            notice = UiKit.Text(banner, "", "laws-copy");
            notice.AddToClassList("ui-grow");
            var panes = Box("laws-panes", body);
            nav = Box("laws-nav", panes);
            var tabs = Box("ui-row", nav);
            laws = UiKit.PressKey(tabs, "laws.title", () => Switch(false));
            world = UiKit.PressKey(tabs, "laws.world", () => Switch(true));
            laws.AddToClassList("laws-half");
            world.AddToClassList("laws-half");
            search = UiKit.Input(nav, 64);
            search.SetValueWithoutNotify("");
            search.RegisterValueChangedCallback(_ => { Invalidate(); UpdateRows(true); });
            filter = UiKit.Press(nav, "", () => { changedOnly = !changedOnly; Invalidate(); UpdateRows(true); });
            list = Scroll("ui-scroll", nav);
            inspector = Box("laws-inspector", panes);
            back = UiKit.PressKey(inspector, "laws.back", Back);
            detail = Scroll("ui-scroll", inspector);
            actions = Box("laws-actions", inspector);
            panes.RegisterCallback<GeometryChangedEvent>(e =>
            {
                bool single = e.newRect.width < splitWidth * Math.Max(1f, body.resolvedStyle.fontSize / 13f);
                if (narrow == single) return;
                narrow = single;
                LayoutPanes();
            });
            body.RegisterCallback<FocusInEvent>(e =>
            {
                if (e.target is VisualElement element && detail.contentContainer.Contains(element))
                    detail.ScrollTo(element.GetFirstAncestorOfType<TextField>() ?? element);
            });
            Show(panes, false);
            Show(propose, false);
            Message(Loc.Get("laws.loading"));
        }

        protected override void OnOpened()
        {
            ControlHintsLauncher.MarkUsed(Tab);
            Player.BeginCodexRead();
        }

        protected override void OnClosing() => Player?.EndCodexRead();

        private void Message(string text, bool refusal = false)
        {
            Set(notice, text);
            notice.EnableInClassList("laws-error", refusal);
            Show(banner, text.Length > 0);
        }

        private void LayoutPanes()
        {
            nav.parent.EnableInClassList("laws-single", narrow);
            Show(nav, !narrow || !here.Detail);
            Show(inspector, !narrow || here.Detail);
            Show(back, narrow || history.Count > 0 || here.Draft);
        }

        protected override void Refresh()
        {
            if (!WorldAuthority.TryGetLocalClientId(out ulong id) ||
                !ServiceLocator.Players.TryGetPlayerById(id, out var local) || !ReferenceEquals(local, Player))
            {
                Invalidate();
                here = default;
                history.Clear();
                draft.Clear();
                Close();
                return;
            }
            author = CodexAuthor.ForPlayer(id);
            var previousService = service;
            service = null;
            if (WorldAuthority.IsAuthority) ServiceLocator.Services.TryGet(out service);
            bool personal = WorldAuthority.IsSoloAuthority && service != null;
            var next = Player.ReadCodex();
            if (next == null)
            {
                stale = true;
                Invalidate();
                actions.SetEnabled(false);
                Message(Loc.Get("laws.loading"));
                return;
            }
            bool rebuild = view == null || language != Loc.Current || solo != personal || stale || !ReferenceEquals(previousService, service);
            if (stale) Message("");
            stale = false;
            actions.SetEnabled(true);
            if (rebuild || view.ColonyAuthor != next.ColonyAuthor || view.Proposal != next.Proposal ||
                view.Economy != next.Economy || view.MaxAxes != next.MaxAxes)
            {
                Invalidate();
                rebuild = true;
            }
            if (view == null || solo != personal || !next.Economy) viaColony = !personal;
            solo = personal;
            languageChanged = language != Loc.Current;
            language = Loc.Current;
            if (!here.Draft && view != null && (here.World || expired || here.Law == 0) && !SameLaws(view, next))
            {
                Invalidate();
                rebuild = true;
            }
            view = next;
            Show(nav.parent, true);
            Show(propose, true);
            Set(balance, solo ? Loc.Format("laws.energy", Value(service.Balance(author))) : Money());
            if (expectedLaw == 0 && here.Law == 0 && view.Laws.Length > 0) here.Law = view.Laws[0].Id;
            if (expectedLaw == 0 && !here.World && !here.Draft && here.Law != 0 && view.IndexOf(here.Law) < 0 && !expired)
            {
                Invalidate();
                amount = offer = null;
                expired = true;
                rebuild = true;
            }
            if (!expired && view.IndexOf(here.Law) >= 0) previousIndex = view.IndexOf(here.Law);
            if (rebuild) Rebuild(false);
            else
            {
                UpdateRows(false);
                UpdateValues();
            }
            ReceivePayment();
        }

        private static bool SameLaws(CodexReading a, CodexReading b)
        {
            if (a.Laws.Length != b.Laws.Length) return false;
            for (int i = 0; i < a.Laws.Length; i++)
                if (a.Laws[i].Id != b.Laws[i].Id) return false;
            return true;
        }

        private int Selection => here.Draft ? -1 : here.World ? here.Axis : here.Law;
        private void Remember()
        {
            here.Search = search.value;
            here.ChangedOnly = changedOnly;
            here.ListY = list.scrollOffset.y;
            here.DetailY = detail.scrollOffset.y;
            if (history.Count >= historyLimit) history.Clear();
            history.Push(here);
        }

        private void Switch(bool toWorld)
        {
            Go(new Location { World = toWorld, Axis = here.Axis, Law = here.Law });
        }

        private void Select(int key, bool axis, bool linked)
        {
            if (linked)
            {
                Remember();
                if (axis) changedOnly = false;
                else search.SetValueWithoutNotify("");
            }
            Go(new Location
            {
                World = axis, Axis = axis ? key : here.Axis, Law = axis ? here.Law : key,
                Detail = true, ListY = linked ? 0 : list.scrollOffset.y
            });
        }

        private void Go(Location target)
        {
            expectedLaw = 0;
            here = target;
            if (here.Law == 0 && view.Laws.Length > 0) here.Law = view.Laws[0].Id;
            expired = !here.World && !here.Draft && here.Law != 0 && view.IndexOf(here.Law) < 0;
            if (view.IndexOf(here.Law) >= 0) previousIndex = view.IndexOf(here.Law);
            amount = offer = null;
            Invalidate();
            Message("");
            Rebuild(true);
        }

        private void Back()
        {
            if (review != null || discard)
            {
                Invalidate();
                UpdatePayment();
                if (actions.childCount > 0) submit.Focus();
                else propose.Focus();
                return;
            }
            if (history.Count > 0)
            {
                var origin = history.Pop();
                search.SetValueWithoutNotify(origin.Search ?? "");
                changedOnly = origin.ChangedOnly;
                Go(origin);
            }
            else Switch(here.World);
        }

        protected override bool DismissChild()
        {
            if (Player.LawsPending && !discard) return false;
            if (discard || review != null || here.Draft || here.Detail && narrow || history.Count > 0)
            {
                Back();
                return true;
            }
            return false;
        }

        protected override bool AllowExit()
        {
            if (!Dirty) return true;
            AskDiscard(() => { draft.Clear(); here = default; history.Clear(); Close(); });
            return false;
        }

        private void AskDiscard(Action accept)
        {
            Invalidate();
            discard = true;
            Message(Loc.Get("laws.discard"));
            UiKit.PressKey(banner, "laws.delete", () => { Invalidate(); accept(); }).AddToClassList("laws-danger");
            var keep = UiKit.PressKey(banner, "menu.cancel", () => { Invalidate(); UpdatePayment(); });
            keep.Focus();
            nav.parent.SetEnabled(false);
            propose.SetEnabled(false);
        }

        private void Rebuild(bool restore)
        {
            float y = expired ? 0 : restore ? here.DetailY : detail.scrollOffset.y;
            float listY = restore ? here.ListY : list.scrollOffset.y;
            var focused = body.panel?.focusController?.focusedElement as VisualElement;
            var input = restore ? null : focused as TextField ?? focused?.GetFirstAncestorOfType<TextField>();
            int cursor = input?.cursorIndex ?? 0, anchor = input?.selectIndex ?? 0;
            bool editingAmount = input != null && input == energyInput;
            bool editingMoney = input != null && input == moneyInput;
            var editingRow = input != null && here.Draft ? draft.Find(row => row.Input == input) : null;
            energyInput = moneyInput = null;
            LayoutPanes();
            propose.text = Loc.Get(Dirty ? "laws.resume" : "laws.propose");
            search.textEdition.placeholder = Loc.Get("laws.search");
            UpdateRows(restore || languageChanged);
            languageChanged = false;
            detail.Clear();
            actions.Clear();
            updateDetail.Clear();
            if (expectedLaw > 0) Copy(Loc.Format("laws.acceptedId", expectedLaw));
            else if (here.Draft) BuildDraft();
            else if (here.World) BuildAxis();
            else if (expired)
            {
                Copy(Loc.Format("laws.expired", here.Law));
                if (view.Laws.Length > 0)
                {
                    int nearest = view.Laws[Math.Min(previousIndex, view.Laws.Length - 1)].Id;
                    UiKit.Press(detail, Loc.Format("laws.nearest", nearest), () => Select(nearest, false, false));
                }
            }
            else if (view.Laws.Length > 0) BuildLaw();
            else Copy(Loc.Get("laws.empty"));
            if (expectedLaw == 0 && (here.Draft || here.World || !expired && here.Law > 0)) BuildPayment();
            UpdateValues();
            TextField restoreInput = editingAmount ? energyInput : editingMoney ? moneyInput : editingRow?.Input;
            int ticket = ++generation;
            body.schedule.Execute(() =>
            {
                if (ticket != generation || !IsOpen) return;
                detail.scrollOffset = new Vector2(0, y);
                list.scrollOffset = new Vector2(0, listY);
                if (restoreInput != null && restoreInput.panel != null)
                {
                    restoreInput.Focus();
                    restoreInput.SelectRange(cursor, anchor);
                    return;
                }
                if (!restore) return;
                if (here.Detail && back.resolvedStyle.display == DisplayStyle.Flex) back.Focus();
                else if (rows.TryGetValue(Selection, out var selected)) selected.Focus();
                else laws.Focus();
            });
        }

        private void UpdateValues()
        {
            foreach (var update in updateDetail) update();
            UpdatePayment();
        }
    }
}
