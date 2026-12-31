using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Unity.Mathematics;
using TMPro;
using TheRavine.EntityControl;
using TheRavine.EntityControl.Virology;
using TheRavine.ViewControl;


public class EntityView : AEntityView
{
#if UNITY_EDITOR
    [SerializeField] private TheRavine.EntitySystem.AI.Perception.SpatialMemory.Layers spatialLayers;

    private void OnDrawGizmosSelected()
    {
        if (spatialLayers == 0 || UnityEditor.Selection.activeGameObject != gameObject) return;
        if (ViewModel is EntityViewModel vm && vm.Entity is EntityModel model && !model.IsDisposed)
            model.Memory?.Draw(spatialLayers, transform.position);
    }
#endif
    [SerializeField] private TextMeshPro label;
    [SerializeField] private float stressVisibleThreshold = 0.05f;
    [SerializeField, Min(0f)] private float nameRadius = 10f;
    [SerializeField, Range(0f, 1f)] private float hurtBelow = 0.35f;
    public GameObject LabelObject => label.gameObject;

    private static readonly string[] ActionNames = System.Enum.GetNames(typeof(EntityAction));
    private static readonly string[] GoalNames   = System.Enum.GetNames(typeof(SharedHierarchicalBrain.Goal));

    private const string ParasiteHex = "#FF7366";
    private const string SymbiontHex = "#73FF80";
    private const string TamedHex    = "#A6A6A6";
    private const string DimHex      = "#8C8C8C";
    private const string LeaderHex   = "#FFD24D";
    private const string JuvenileHex = "#9FE8FF";
    private const string HungryHex   = "#FFA040";
    private const string PanicHex    = "#FF4040";
    private const string SatedHex    = "#7CD67C";
    private const string StressHex   = "#D080FF";
    private const string CarryHex    = "#E0C080";
    private const string NeutralInkHex = "#A3A094";
    private const string SignalHex = "#D0925C";

    private static readonly string[] CasteHex  = { "#D9D9D9", "#FF5A5A", "#5AD1FF", "#FFB3E6" };
    private static readonly string[] CasteName = { "Worker", "Soldier", "Scout", "Nurse" };

    private static readonly string[] PlanHex =
        { "#8FE36B", "#E3C46B", "#6BB5E3", "#E36B6B", "#9A9AE3", "#FF8C42", "#E36BC8", "#6BE3D2", "#B5E36B", "#D8B48A" };
    private const string WildHex = "#C08040";

    private static readonly string[] SourceHex = { "#FFFFFF", "#FFE04D", "#66E0FF" };
    private static readonly string[] SourceTag = { "NN", "IN", "PL" };

    private static readonly string[] Gradient = BuildGradient();

    private readonly StringBuilder _sb = new(256);
    private readonly CreatureTint _tint = new();

    private struct LabelKey : System.IEquatable<LabelKey>
    {
        public int  Colony, Kind, Leader, Plan, Source, Action;
        public int  Hp, HpBucket, En, EnBucket, Carry, Flags, Stress, Kin;
        public int  Speech, Viral, ViralTamed, ViralSign, ViralMagnitude;
        public int  Full, Near, State;

        public bool Equals(LabelKey o)
            => Colony == o.Colony && Kind == o.Kind && Leader == o.Leader && Plan == o.Plan && Source == o.Source
            && Action == o.Action && Hp == o.Hp && HpBucket == o.HpBucket && En == o.En && EnBucket == o.EnBucket
            && Carry == o.Carry && Flags == o.Flags && Stress == o.Stress && Kin == o.Kin && Speech == o.Speech && Viral == o.Viral
            && ViralTamed == o.ViralTamed && ViralSign == o.ViralSign && ViralMagnitude == o.ViralMagnitude
            && Full == o.Full && Near == o.Near && State == o.State;
    }

    private LabelKey _key;
    private bool     _hasKey;

    // Only what the short label shows, so that nothing else rewrites it.
    private LabelKey ShortKeyOf(EntityModel model)
    {
        var stats = model.Stats;
        var virology = model.Virology;
        bool sick = virology != null && virology.TryGetViralSummary(out float net, out _, out bool tamed) && !tamed && net < 0f;
        var state = LabelView.StateOf((model.InstinctLatches & InstinctBits.Panic) != 0, stats.Hp / stats.MaxHealth, hurtBelow, model.IsHungry, sick);
        var key = new LabelKey { State = (int)state };
        if (!LabelView.IsNear(model.Position2D, nameRadius, _hasKey && _key.Near == 1)) return key;

        key.Near   = 1;
        key.Colony = model.Colony != null ? model.Colony.ColonyId : 0;
        key.Kind   = model.IsWild ? 1 : model.IsJuvenile ? 2 : 3 + (int)model.Caste;
        key.Kin    = KinObserver.IsKin(ColonyState.PhenotypeId(model.Colony)) ? 1 : 0;
        key.Leader = model.IsLeader ? 1 : 0;
        return key;
    }

    private void WriteShort(EntityModel model, in LabelKey key)
    {
        var sb = _sb;
        if (key.Near == 1)
        {
            Open(sb, key.Kin == 1 ? ColonyPhenotype.Hex(ColonyState.PhenotypeId(model.Colony)) : NeutralInkHex);
            sb.Append(model.IsWild ? "Wild" : model.IsLeader ? "Leader" : model.IsJuvenile ? "Young" : CasteName[(int)model.Caste]);
            if (model.Colony != null && !model.IsWild) sb.Append(" C").Append(ColonyPhenotype.Code(model.Colony.ColonyId));
            sb.Close();
        }
        if (key.State == (int)LabelState.None) return;
        if (key.Near == 1) sb.Append('\n');
        Open(sb, SignalHex).Append(LabelView.Text((LabelState)key.State)).Close();
    }

    private LabelKey KeyOf(EntityModel model)
    {
        var stats = model.Stats;
        float hp = stats.Hp, en = stats.En;
        var own = model.Speech.Own;
        var plan = model.Plan != null ? model.Plan.Kind : PlanKind.Count;
        bool running = model.IsCommandRunning;

        var key = new LabelKey
        {
            Full     = 1,
            Colony   = model.Colony != null ? model.Colony.ColonyId : 0,
            Kind     = model.IsWild ? 1 : model.IsJuvenile ? 2 : 3 + (int)model.Caste,
            Kin      = KinObserver.IsKin(ColonyState.PhenotypeId(model.Colony)) ? 1 : 0,
            Leader   = model.IsLeader ? 1 : 0,
            Plan     = plan < PlanKind.Count ? (int)plan : (int)PlanKind.Count + (int)model.Brain.CurrentGoal,
            Source   = running ? (int)model.CurrentSource : -1,
            Action   = running ? (int)model.LastAction : -1,
            Hp       = (int)hp,
            HpBucket = math.clamp((int)math.round(hp / stats.MaxHealth * 10f), 0, 10),
            En       = (int)en,
            EnBucket = math.clamp((int)math.round(en / stats.MaxEnergy * 10f), 0, 10),
            Carry    = model.Carrying > 0f ? (int)model.Carrying + 1 : 0,
            Flags    = (model.IsHungry ? 1 : 0) | ((model.InstinctLatches & InstinctBits.Panic) != 0 ? 2 : 0) | (model.IsSated ? 4 : 0),
            Stress   = model.Stress > stressVisibleThreshold ? (int)(model.Stress * 100f) + 1 : 0,
            Speech   = own.Len > 0 ? (own.Tokens << 8 | own.Len) + 1 : 0,
        };

        var virology = model.Virology;
        if (virology != null && virology.TryGetViralSummary(out float net, out int viralCount, out bool allTamed))
        {
            key.Viral          = viralCount;
            key.ViralTamed     = allTamed ? 1 : 0;
            key.ViralSign      = net > 0f ? 1 : net < 0f ? -1 : 0;
            key.ViralMagnitude = (int)math.abs(net * 10f);
        }
        return key;
    }

    private static string[] BuildGradient()
    {
        var g = new string[11];
        for (int i = 0; i < g.Length; i++)
            g[i] = "#" + ColorUtility.ToHtmlStringRGB(Color.Lerp(new Color(1f, 0.25f, 0.2f), new Color(0.35f, 1f, 0.4f), i / 10f));
        return g;
    }

    private static string Grad(float fraction) => Gradient[math.clamp((int)math.round(fraction * 10f), 0, 10)];

    protected override void SetupBindings()
    {
        var vm = (EntityViewModel)ViewModel;
        var model = (EntityModel)vm.Entity;
        label.richText = true;
        label.color    = Color.white;
        ViewOrientedTransform.Attach(label.gameObject, ViewOrientMode.Full);
        _tint.Bind(CollectBodyRenderers());

        _bound = model;
        model.OnUpdate += RefreshLabel;
    }

    private EntityModel _bound;
    private void RefreshLabel() => Render(_bound);

    protected override void Unbind()
    {
        if (_bound != null) _bound.OnUpdate -= RefreshLabel;
        _bound = null;
    }

    private Renderer[] CollectBodyRenderers()
    {
        var all = GetComponentsInChildren<Renderer>(true);
        var body = new List<Renderer>(all.Length);
        for (int i = 0; i < all.Length; i++)
            if (all[i].GetComponent<TMP_Text>() == null) body.Add(all[i]);
        return body.ToArray();
    }

    private void Render(EntityModel model)
    {
        int phenotypeId = ColonyState.PhenotypeId(model.Colony);
        _tint.Apply(phenotypeId, model.AgeFraction);

        if (!label.gameObject.activeInHierarchy) return;

        bool full = LabelView.Full || KinObserver.IsKin(phenotypeId);
        var key = full ? KeyOf(model) : ShortKeyOf(model);
        if (_hasKey && key.Equals(_key)) return;
        _key    = key;
        _hasKey = true;

        var sb = _sb;
        sb.Clear();
        if (full) WriteFull(model, in key);
        else WriteShort(model, in key);
        label.SetText(sb);
    }

    private void WriteFull(EntityModel model, in LabelKey key)
    {
        var sb = _sb;
        var colony = model.Colony;
        if (colony != null)
            Open(sb, key.Kin == 1 ? ColonyPhenotype.Hex(ColonyState.PhenotypeId(colony)) : NeutralInkHex).Append('C').Append(ColonyPhenotype.Code(colony.ColonyId)).Close();

        if (model.IsWild) Open(sb.Append(' '), WildHex).Append("wild").Close();
        else if (model.IsJuvenile) Open(sb.Append(' '), JuvenileHex).Append("juv").Close();
        else
        {
            int caste = (int)model.Caste;
            Open(sb.Append(' '), CasteHex[caste]).Append(CasteName[caste]).Close();
        }
        if (model.IsLeader) sb.Append(' ').Append("<b>").Append("<color=").Append(LeaderHex).Append(">[LEAD]</color></b>");
        sb.Append('\n');

        var plan = model.Plan != null ? model.Plan.Kind : PlanKind.Count;
        if (plan < PlanKind.Count) Open(sb, PlanHex[(int)plan]).Append(PlanCatalog.Names[(int)plan]).Close();
        else Open(sb, DimHex).Append(GoalNames[(int)model.Brain.CurrentGoal]).Close();

        sb.Append(" > ");
        if (model.IsCommandRunning)
        {
            int src = (int)model.CurrentSource;
            int action = (int)model.LastAction;
            Open(sb, SourceHex[src]).Append((uint)action < (uint)ActionNames.Length ? ActionNames[action] : "?").Close();
            Open(sb.Append(' '), DimHex).Append('[').Append(SourceTag[src]).Append(']').Close();
        }
        else Open(sb, DimHex).Append("idle").Close();
        sb.Append('\n');

        var stats = model.Stats;
        float hp = stats.Hp, en = stats.En;
        Open(sb, Grad(hp / stats.MaxHealth)).Append((int)hp).Append(" HP").Close();
        sb.Append(" / ");
        Open(sb, Grad(en / stats.MaxEnergy)).Append((int)en).Append(" EN").Close();
        if (model.Carrying > 0f)
            Open(sb.Append(' '), CarryHex).Append("+").Append((int)model.Carrying).Append(" carry").Close();
        sb.Append('\n');

        int flags = 0;
        if (model.IsHungry)                                        Flag(sb, ref flags, HungryHex, "HUNGRY");
        if ((model.InstinctLatches & InstinctBits.Panic) != 0)     Flag(sb, ref flags, PanicHex, "PANIC");
        if (model.IsSated)                                         Flag(sb, ref flags, SatedHex, "SATED");
        if (model.Stress > stressVisibleThreshold)
        {
            if (flags++ > 0) sb.Append(' ');
            Open(sb, StressHex).Append("STRESS ").Append((int)(model.Stress * 100f)).Append('%').Close();
        }
        if (flags > 0) sb.Append('\n');

        var own = model.Speech.Own;
        Open(sb, DimHex).Append(own.Len > 0 ? SpeechLexicon.Default.Label(own.Tokens, own.Len) : "-").Close();

        var virology = model.Virology;
        if (virology != null && virology.TryGetViralSummary(out float net, out int viralCount, out bool allTamed))
        {
            string hex = allTamed ? TamedHex : net > 0f ? SymbiontHex : net < 0f ? ParasiteHex : DimHex;
            Open(sb.Append('\n'), hex).Append("V:").Append(viralCount).Append(' ')
                .Append(net >= 0f ? '+' : '-').Append((int)math.abs(net * 10f) / 10).Append('.')
                .Append((int)math.abs(net * 10f) % 10).Close();
        }
    }

    private static void Flag(StringBuilder sb, ref int flags, string hex, string text)
    {
        if (flags++ > 0) sb.Append(' ');
        Open(sb, hex).Append(text).Close();
    }

    private static StringBuilder Open(StringBuilder sb, string hex) => sb.Append("<color=").Append(hex).Append('>');
}

internal static class RichTextExtensions
{
    public static StringBuilder Close(this StringBuilder sb) => sb.Append("</color>");
}
