using System;
using UnityEngine;
using UnityEngine.UIElements;

using TheRavine.EntityControl;

// The skills of the player: the graph, and one card for the skill under the pointer.
public sealed class SkillGraphPanel : WindowPanel
{
    private VisualElement _body;
    private SkillGraphMenu _menu;
    private SkillGraphCanvas _canvas;
    private VisualElement _nextLink;
    private Label _budget;
    private Label _pool, _preview;
    private VisualElement _poolMeter;
    private Button _invest;
    private Button _linksButton;
    private ScrollView _reading;
    private Button _auto;
    private VisualElement _help;
    private VisualElement _card;
    private Label _cardTitle;
    private Label _cardState;
    private VisualElement _cardProgress;
    private Label _cardEffect;
    private Label _cardTraining;
    private Label _cardNumbers;
    private Button _numbersButton;
    private VisualElement _confirm;

    private PlayerSkillGraph _graph;
    private ISkillGraphCommands _commands;
    private readonly SkillGraphSnapshot _snapshot = new();
    private int _shownSkill = -1;
    private int _pendingU = -1;
    private int _pendingV = -1;
    private int _revision = int.MinValue;
    private int _version = int.MinValue;
    private int _checksum;
    private bool _numbersShown;

    public static event Action Opened;

    protected override HintAction Tab => HintAction.Skills;
    protected override string SheetName => "SkillGraph";
    protected override int RefreshMs => 250;

    public static bool TryGetLocalGraph(out PlayerSkillGraph graph)
    {
        graph = TryGetLocal(out PlayerEntity player) ? player.SkillGraph : null;
        return graph != null;
    }

    public static void ToggleLocal()
    {
        if (TryGetLocalGraph(out _)) Toggle<SkillGraphPanel>();
    }

    // The terminal holds the input, so its command does not wait for the gameplay map.
    public static void ToggleFromTerminal()
    {
        if (TryGetLocalGraph(out _)) Toggle<SkillGraphPanel>(true);
    }

    protected override void OnOpened() => Opened?.Invoke();

    protected override void Build(VisualElement body)
    {
        _graph = Player.SkillGraph;
        _commands = _graph;
        _body = body;

        _canvas = new SkillGraphCanvas();
        _canvas.NodeHovered += OnNodeHovered;
        _canvas.NodeUnhovered += OnNodeUnhovered;
        _canvas.NodeClicked += OnNodeClicked;
        _canvas.NodeContextClicked += OnNodeContextClicked;
        _canvas.EdgeClicked += OnEdgeClicked;
        _canvas.BackgroundPressed += OnBackgroundPressed;
        var fitButton = PressKey("skills.fit_graph", () =>
        {
            OnBackgroundPressed();
            _canvas.ResetView();
        });
        fitButton.AddToClassList("skill-canvas__fit");
        _canvas.Add(fitButton);
        body.Add(_canvas);

        var window = body.parent;
        window.parent.RegisterCallback<GeometryChangedEvent>(evt =>
            window.EnableInClassList("skill-portrait", evt.newRect.width < evt.newRect.height));
        var side = Box("skill-side", body);
        var heading = Box("skill-heading", side);
        UiKit.Emblem(heading, "skill-tree", ctx => SlavicMotifs.DrawRune(ctx,
            ctx.visualElement.contentRect, SlavicMotifs.RuneKind.WorldTree, ctx.visualElement.resolvedStyle.color));
        _budget = Text(string.Empty, "skill-budget");
        heading.Add(_budget);
        _nextLink = Meter(side);
        _pool = Text(string.Empty, "skill-budget");
        side.Add(_pool);
        _poolMeter = Meter(side);
        _reading = UiKit.Scroll(side, "skill-reading");
        BuildHelp(_reading);
        BuildCard(_reading);
        var tools = Box("skill-tools", side);
        _auto = Press(string.Empty, OnAutoClicked);
        tools.Add(_auto);

        _menu = new SkillGraphMenu();
        body.Add(_menu);
        BuildConfirm(body);
        ApplyNumbers();
    }

    private void BuildHelp(VisualElement side)
    {
        _help = Box("skill-card", side);
        _help.Add(UiStyle.Reading(TextKey("skills.select_a_skill_or_link_to", "reading")));
        var legend = Box("skill-legend", _help);
        _help.Add(TextKey("ui.ring", "reading"));
        Legend(legend, "skill-legend__mark--open", "skills.learned");
        Legend(legend, "skill-legend__mark--available", "skills.linked_grows_with_practice");
        Legend(legend, "skill-legend__mark--silhouette", "skills.link_required");
        Legend(legend, "skill-legend__mark--pruned", "skills.branch_pruned");
    }

    private static void Legend(VisualElement parent, string mark, string text)
    {
        var row = Box("skill-legend__row", parent);
        Box("skill-legend__mark", row).AddToClassList(mark);
        row.Add(TextKey(text, "skill-legend__text"));
    }

    private void BuildCard(VisualElement side)
    {
        _card = Box("skill-card", side);
        _cardTitle = Text(string.Empty, "skill-card__title");
        _cardState = Text(string.Empty, "skill-card__state");
        _card.Add(_cardTitle);
        _card.Add(_cardState);
        _cardProgress = Meter(_card);
        _cardEffect = Text(string.Empty, "skill-card__effect");
        _cardTraining = Sentence(string.Empty, "reading");
        _numbersButton = Press(string.Empty, ToggleNumbers);
        _numbersButton.AddToClassList("skill-card__button");
        _cardNumbers = Text(string.Empty, "skill-card__numbers");
        _card.Add(_cardEffect);
        _card.Add(_cardTraining);
        _preview = Sentence(string.Empty, "reading");
        _card.Add(_preview);
        _invest = PressKey("skills.invest", () =>
        {
            if (_shownSkill >= 0 && _commands.Invest(_shownSkill)) Refresh();
        });
        _invest.AddToClassList("skill-card__button");
        _card.Add(_invest);
        _linksButton = PressKey("skills.manage_links", () =>
        {
            if (_shownSkill >= 0) OpenNodeMenu(_shownSkill);
        });
        _linksButton.AddToClassList("skill-card__button");
        _card.Add(_linksButton);
        _card.Add(_numbersButton);
        _card.Add(_cardNumbers);
        Show(_card, false);
    }

    private void BuildConfirm(VisualElement body)
    {
        _confirm = Box("skill-confirm", body);
        var box = Box("skill-confirm__box", _confirm);
        box.Add(UiStyle.Reading(TextKey("skills.prune_branch_skills_freeze_until_restored", "reading")));
        var row = Box("skill-confirm__row", box);
        row.Add(PressKey("skills.prune", ConfirmPrune));
        row.Add(PressKey("menu.cancel", CancelPrune));
        Show(_confirm, false);
    }

    private static VisualElement Meter(VisualElement parent)
    {
        var track = Box("meter", parent);
        track.AddToClassList("skill-meter");
        return Box("meter__fill", track);
    }

    protected override void Refresh()
    {
        if (_graph == null || _graph.IsDisposed)
        {
            Close();
            return;
        }
        int revision = _graph.Revision;
        int version = _graph.StateVersion;
        int checksum = SkillGraphQuery.Checksum(_graph);
        if (revision == _revision && version == _version && checksum == _checksum) return;

        _revision = revision;
        _version = version;
        _checksum = checksum;
        SkillGraphQuery.Fill(_graph, _snapshot);
        _canvas.Bind(_snapshot, _graph.Atlas);
        _auto.text = _snapshot.AutoMode ? Loc.Get("skills.auto_links_on") : Loc.Get("skills.auto_links_off");
        _auto.EnableInClassList(SelectedClass, _snapshot.AutoMode);
        Set(_pool, Loc.Get("skills.pool") + " · " + _snapshot.XpPool.ToString("0.00") + " / " + _snapshot.InvestStepXp.ToString("0.##"));
        _poolMeter.style.width = Length.Percent(100f * Mathf.Clamp01(_snapshot.XpPool / _snapshot.InvestStepXp));
        Set(_budget, SkillGraphText.BudgetLine(_snapshot));
        _nextLink.style.width = Length.Percent(SkillGraphText.NextLinkShare(_snapshot) * 100f);
        if (_shownSkill >= 0)
        {
            if (_snapshot.SlotOf(_shownSkill) < 0) OnBackgroundPressed();
            else ShowSkill(_shownSkill);
        }
    }

    private string Name(int skill) => SkillGraphText.DisplayName(_graph.Atlas.SkillAt(skill).Name);

    private string Blocker()
        => _snapshot.Available <= 0
            ? Loc.Get("skills.no_links_the_bar_shows_progress")
            : Loc.Get("skills.one_skill_must_already_be_learned");

    private Vector2 MenuPoint(Vector2 canvasPoint) => _canvas.ChangeCoordinatesTo(_body, canvasPoint);

    private void OnBackgroundPressed()
    {
        _menu.Hide();
        _shownSkill = -1;
        _reading.scrollOffset = Vector2.zero;
        _canvas.Highlight(-1);
        Show(_card, false);
        Show(_help, true);
    }

    private void OnAutoClicked()
    {
        _commands.ToggleAutoMode();
        Refresh();
    }

    private void ToggleNumbers()
    {
        _numbersShown = !_numbersShown;
        ApplyNumbers();
    }

    private void ApplyNumbers()
    {
        _numbersButton.text = _numbersShown ? Loc.Get("body.hide_calculation") : Loc.Get("body.show_calculation");
        Show(_cardNumbers, _numbersShown);
        _canvas.EnableInClassList(SkillGraphCanvas.ClassPlain, !_numbersShown);
    }

    // The card keeps the last skill, so the pointer can reach its button.
    private void ShowSkill(int skill)
    {
        int slot = _snapshot.SlotOf(skill);
        if (slot < 0) return;

        if (_shownSkill != skill)
        {
            _reading.scrollOffset = Vector2.zero;
            _canvas.Highlight(skill);
            _shownSkill = skill;
        }
        Show(_help, false);
        Show(_card, true);
        var state = _snapshot.State[slot];
        bool known = state != SkillVertexState.Silhouette && state != SkillVertexState.Island;
        _invest.SetEnabled(_snapshot.Investable[slot]);
        string preview = _snapshot.Investable[slot]
            ? Loc.Get("skills.level") + _snapshot.InvestLevels[slot].ToString("+0.00") + " · "
                + Loc.Get("skills.invest_change") + " " + (_snapshot.InvestDelta[slot] * 100f).ToString("+0.##;-0.##;0") + "%"
            : state == SkillVertexState.Open || state == SkillVertexState.Available
                ? Loc.Get("skills.pool_low") : Loc.Get("skills.link_required");
        Set(_preview, preview);
        Set(_cardTitle, Name(skill));
        Set(_cardState, SkillGraphText.StateLine(_snapshot, slot));
        _cardProgress.parent.style.display = known ? DisplayStyle.Flex : DisplayStyle.None;
        _cardProgress.style.width = Length.Percent(Mathf.Clamp01(_snapshot.Fraction[slot]) * 100f);
        Set(_cardEffect, SkillGraphText.EffectLine(_graph.Atlas, _snapshot, slot));
        Set(_cardTraining, SkillGraphText.SourcesLine(_graph.Atlas, skill));
        Show(_numbersButton, known);
        Show(_cardNumbers, known && _numbersShown);
        Set(_cardNumbers, SkillGraphText.Numbers(_snapshot, slot));
    }

    // Hover only highlights the node and its incident edges; selection stays locked for Invest.
    private void OnNodeHovered(int skill) => _canvas.SetHovered(skill);

    private void OnNodeUnhovered(int skill) => _canvas.ClearHovered(skill);

    private void OnNodeClicked(int skill)
    {
        if (_snapshot.SlotOf(skill) < 0) return;
        _menu.Hide();
        ShowSkill(skill);
    }

    private void OnNodeContextClicked(int skill)
    {
        if (_snapshot.SlotOf(skill) < 0) return;
        ShowSkill(skill);
        OpenNodeMenu(skill);
    }

    private void OpenNodeMenu(int skill)
    {
        int slot = _snapshot.SlotOf(skill);
        if (slot < 0) return;

        var state = _snapshot.State[slot];
        _menu.Begin(Name(skill), SkillGraphText.EffectLine(_graph.Atlas, _snapshot, slot));
        if (state == SkillVertexState.Silhouette || state == SkillVertexState.Island || state == SkillVertexState.Pruned)
        {
            bool restore = state == SkillVertexState.Pruned;
            bool offered = false, usable = false;
            for (int e = 0; e < _snapshot.EdgeCount; e++)
            {
                if (_snapshot.EdgeKind[e] is not (SkillEdgeKind.Potential or SkillEdgeKind.PrunedBridge or SkillEdgeKind.IslandLink)) continue;
                int from = _snapshot.EdgeFrom[e], to = _snapshot.EdgeTo[e];
                if (from != skill && to != skill) continue;

                int other = from == skill ? to : from;
                int otherSlot = _snapshot.SlotOf(other);
                if (otherSlot < 0 || _snapshot.State[otherSlot] != SkillVertexState.Open) continue;

                bool can = restore ? _commands.CanRestore(other, skill) : _commands.CanBuild(other, skill);
                int cost = restore ? SkillGraphTopology.RestoreCost : SkillGraphTopology.BuildCost;
                string label = (restore ? Loc.Get("skills.restore_branch_via") : Loc.Get("skills.learn_via")) + Name(other) + Loc.Get("skills.cost") + cost + ")";
                int from0 = other, to0 = skill;
                _menu.AddOption(label, can, () =>
                {
                    if (restore) _commands.Restore(from0, to0);
                    else _commands.Build(from0, to0);
                    Refresh();
                });
                offered = true;
                usable |= can;
            }
            if (!offered) _menu.AddNote(Loc.Get("skills.no_link_to_a_learned_skill"));
            else if (!usable) _menu.AddNote(Blocker());
        }
        else
        {
            _menu.AddNote(Loc.Get("skills.already_in_graph"));
            _menu.AddNote(SkillGraphText.SourcesLine(_graph.Atlas, skill));
        }
        _menu.Present(MenuPoint(_canvas.SlotPosition(slot)), _body.contentRect.size);
    }

    private void OnEdgeClicked(int u, int v, SkillEdgeKind kind)
    {
        int slotU = _snapshot.SlotOf(u), slotV = _snapshot.SlotOf(v);
        if (slotU < 0 || slotV < 0) return;

        string title = Name(u) + " - " + Name(v);
        if (kind is SkillEdgeKind.Potential or SkillEdgeKind.PrunedBridge or SkillEdgeKind.IslandLink)
        {
            bool pruned = _snapshot.State[slotU] == SkillVertexState.Pruned || _snapshot.State[slotV] == SkillVertexState.Pruned;
            bool can = pruned ? _commands.CanRestore(u, v) : _commands.CanBuild(u, v);
            _menu.Begin(title, pruned ? Loc.Get("skills.branch_pruned_here") : Loc.Get("skills.link_to_learn_a_neighbouring_skill"));
            _menu.AddOption(pruned ? Loc.Get("skills.restore_branch_cost") + SkillGraphTopology.RestoreCost + ")" : Loc.Get("skills.create_link_cost") + SkillGraphTopology.BuildCost + ")", can, () =>
            {
                if (pruned) _commands.Restore(u, v);
                else _commands.Build(u, v);
                Refresh();
            });
            if (!can) _menu.AddNote(Blocker());
        }
        else if (kind == SkillEdgeKind.Bridge || (kind == SkillEdgeKind.ActiveFrontier && _graph.Topology.IsBridge(u, v)))
        {
            bool can = _commands.CanPrune(u, v);
            _menu.Begin(title, Loc.Get("skills.this_is_the_branch_s_only"));
            _menu.AddOption(Loc.Get("skills.prune_for_free"), can, () =>
            {
                _pendingU = u;
                _pendingV = v;
                Show(_confirm, true);
                _confirm.Query<Button>().Last()?.Focus();
            });
            if (!can) _menu.AddNote(Loc.Get("skills.cannot_prune_the_first_skill_s"));
        }
        else
        {
            _menu.Begin(title, Loc.Get("skills.skills_in_cycles_fade_slower_and"));
        }
        _menu.Present(MenuPoint((_canvas.SlotPosition(slotU) + _canvas.SlotPosition(slotV)) * 0.5f), _body.contentRect.size);
    }

    private void ConfirmPrune()
    {
        Show(_confirm, false);
        if (_pendingU >= 0 && _commands.CanPrune(_pendingU, _pendingV)) _commands.Prune(_pendingU, _pendingV);
        _pendingU = _pendingV = -1;
        Refresh();
    }

    protected override bool DismissChild()
    {
        if (_confirm.style.display.value == DisplayStyle.None)
        {
            if (!_menu.IsShown) return false;
            _menu.Hide();
            return true;
        }
        CancelPrune();
        _invest.Focus();
        return true;
    }

    private void CancelPrune()
    {
        Show(_confirm, false);
        _pendingU = _pendingV = -1;
    }
}
