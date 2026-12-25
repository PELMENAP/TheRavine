using TMPro;
using Unity.Mathematics;
using UnityEngine;

using TheRavine.Base;
using TheRavine.ViewControl;

namespace TheRavine.EntityControl
{
    // Short signals of the fights of players: thin lines on the ground for the act, a number or a word over the one who met the blow.
    // Everything is pooled, and with nothing to show the component is off.
    public sealed class FightView : MonoBehaviour
    {
        private const int ArcPoints = 25;
        private const float Lift = 0.12f;

        [SerializeField, Min(1)] private int labelSlots = 12;
        [SerializeField, Min(1)] private int lineSlots = 18;
        [SerializeField, Min(0.1f)] private float labelSeconds = 0.9f;
        [SerializeField] private float labelHeight = 2.2f, labelRise = 1.4f;
        [SerializeField, Min(0.1f)] private float numberSize = 7f, wordSize = 4.5f;
        [SerializeField, Min(0.01f)] private float lineWidth = 0.1f;
        [SerializeField, Min(0.05f)] private float strikeSeconds = 0.28f, lungeSeconds = 0.4f, markSeconds = 0.35f;
        [SerializeField, Min(0.1f)] private float stanceRadius = 1.6f, recoveryRadius = 1.1f, stanceRecoveryRadius = 1.35f, markRadius = 0.9f;
        [SerializeField, Min(1f)] private float visibleRadius = 90f;
        // --ravine-ink-primary, --ravine-signal-refusal, --ravine-zone-craft, --ravine-stat-energy, --ravine-ink-secondary
        [SerializeField] private Color dealt = new(0.918f, 0.902f, 0.855f, 1f);
        [SerializeField] private Color received = new(0.816f, 0.573f, 0.361f, 1f);
        [SerializeField] private Color guard = new(0.384f, 0.6f, 0.639f, 1f);
        [SerializeField] private Color dodge = new(0.749f, 0.69f, 0.322f, 1f);
        [SerializeField] private Color quiet = new(0.639f, 0.627f, 0.58f, 1f);

        private enum Shape : byte
        {
            Sweep,
            Thrust,
            Ring,
            Turning,
            Closing,
            Mark,
        }

        private struct LabelSlot
        {
            public TextMeshPro Text;
            public Vector3 From;
            public float Age;
            public bool Live;
        }

        private struct LineSlot
        {
            public LineRenderer Line;
            public Transform Follow;
            public Vector3 At;
            public Color Color;
            public Shape Shape;
            public float Angle;
            public float Span;
            public float Radius;
            public float Age;
            public float Seconds;
            public bool Live;
        }

        private static FightView shared;

        private readonly Vector3[] points = new Vector3[ArcPoints];
        private LabelSlot[] labels;
        private LineSlot[] lines;
        private Material material;
        private Camera view;

        // Null where nothing is drawn, as on a dedicated server.
        public static FightView Shared
        {
            get
            {
                if (shared != null || !GraphicsDeviceAvailability.HasDevice) return shared;
                shared = new GameObject("FightView").AddComponent<FightView>();
                return shared;
            }
        }

        private void Awake()
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader != null) material = new Material(shader);
            lines = new LineSlot[material != null ? lineSlots : 0];
            for (int i = 0; i < lines.Length; i++) lines[i].Line = NewLine();
            labels = new LabelSlot[labelSlots];
            for (int i = 0; i < labels.Length; i++) labels[i].Text = NewLabel();
            enabled = false;
        }

        private void OnDestroy()
        {
            if (material != null) Destroy(material);
        }

        public void ShowPose(Transform body, float halfHeight, FightAct act, float2 aim, float reach)
        {
            if (body == null || !UiElements.State.IsOn(UiElement.FightLines) || !Near(body.position)) return;
            var feet = new Vector3(0f, Lift - halfHeight, 0f);
            float angle = math.atan2(aim.y, aim.x);
            ref readonly var r = ref SimulationRules.Frame;
            switch (act)
            {
                case FightAct.Strike:
                    float arc = math.radians(SimulationRules.Active.StrikeArcDegrees);
                    AddLine(Shape.Sweep, null, body.position + feet, angle, arc, reach, strikeSeconds, dealt);
                    AddLine(Shape.Sweep, null, body.position + feet, angle, arc, reach * 0.8f, strikeSeconds, dealt);
                    break;
                case FightAct.Lunge:
                    float length = reach + r.DashDistance;
                    AddLine(Shape.Thrust, null, body.position + feet, angle, 0f, length, lungeSeconds, dealt);
                    AddLine(Shape.Thrust, null, body.position + feet, angle, 0.7f, length, lungeSeconds, dealt);
                    AddLine(Shape.Thrust, null, body.position + feet, angle, -0.7f, length, lungeSeconds, dealt);
                    break;
                case FightAct.Guard:
                    AddLine(Shape.Ring, body, feet, 0f, 2f * math.PI, stanceRadius, r.GuardSeconds, guard);
                    AddLine(Shape.Ring, body, feet + new Vector3(0f, halfHeight, 0f), 0f, 2f * math.PI, stanceRadius, r.GuardSeconds, guard);
                    break;
                case FightAct.Dodge:
                    for (int i = 0; i < 3; i++)
                        AddLine(Shape.Turning, body, feet, i * 2f * math.PI / 3f, math.PI / 3f, stanceRadius, r.DodgeSeconds, dodge);
                    break;
            }
        }

        // Damage is a number; a block and a dodge add their word, so the reason of a small or a large number is seen at once.
        public void ShowBlow(BlowOutcome outcome, Vector3 at, float amount, bool onOwner)
        {
            if (!Near(at)) return;
            Color color = onOwner ? received : dealt;
            Color mark = outcome == BlowOutcome.Blocked ? guard : outcome == BlowOutcome.Hit ? color : dodge;
            if (UiElements.State.IsOn(UiElement.FightLines)) AddLine(Shape.Mark, null, at, 0f, 2f * math.PI, markRadius, markSeconds, mark);
            if (!UiElements.State.IsOn(UiElement.DamageNumbers)) return;

            int index = NextLabel(at, outcome == BlowOutcome.Dodged ? dodge : color, numberSize);
            TextMeshPro text = labels[index].Text;
            switch (outcome)
            {
                case BlowOutcome.Blocked: text.SetText("{0:0} blocked", amount); break;
                case BlowOutcome.Dodged: text.SetText("dodged"); break;
                case BlowOutcome.Caught: text.SetText("{0:0} dodge failed", amount); break;
                default: text.SetText("{0:0}", amount); break;
            }
        }

        // What the owner has to know of a strike that dealt no damage.
        public void ShowResult(Vector3 at, FightResult result)
        {
            if (!UiElements.State.IsOn(UiElement.DamageNumbers)) return;
            string word = result switch
            {
                FightResult.Critter => "caught",
                FightResult.Escaped => "it got away",
                FightResult.Air => "miss",
                FightResult.Kin => "own colony",
                FightResult.Recovering => "not ready",
                FightResult.Tired => "no strength",
                _ => null,
            };
            if (word != null) labels[NextLabel(at, quiet, wordSize)].Text.SetText(word);
        }

        // The ring at the feet closes while the next strike is getting ready, a wider one while the next stance is.
        public void ShowRecovery(Transform body, float halfHeight, FightAct act, float seconds)
        {
            UiElement element = PlayerFight.RecoveryOf(act);
            if (!UiElements.State.IsOn(element, UiPlace.Body)) return;
            Color color = act == FightAct.Guard ? guard : act == FightAct.Dodge ? dodge : quiet;
            float radius = act <= FightAct.Lunge ? recoveryRadius : stanceRecoveryRadius;
            AddLine(Shape.Closing, body, new Vector3(0f, Lift - halfHeight, 0f), 0f, 2f * math.PI, radius, seconds, color, element);
        }

        private bool Near(Vector3 at)
        {
            if (view == null || !view.isActiveAndEnabled) view = Camera.main;
            return view != null && (view.transform.position - at).sqrMagnitude <= visibleRadius * visibleRadius;
        }

        private void LateUpdate()
        {
            float dt = Time.deltaTime;
            bool live = false;
            for (int i = 0; i < labels.Length; i++) live |= StepLabel(ref labels[i], dt);
            for (int i = 0; i < lines.Length; i++) live |= StepLine(ref lines[i], dt);
            enabled = live;
        }

        private bool StepLabel(ref LabelSlot slot, float dt)
        {
            if (!slot.Live) return false;
            slot.Age += dt;
            float t = slot.Age / labelSeconds;
            if (t >= 1f)
            {
                slot.Live = false;
                slot.Text.gameObject.SetActive(false);
                return false;
            }
            slot.Text.transform.position = slot.From + new Vector3(0f, labelRise * EaseOut(t), 0f);
            slot.Text.alpha = Fade(t) * UiElements.State.Look(UiElement.DamageNumbers).Opacity;
            return true;
        }

        private bool StepLine(ref LineSlot slot, float dt)
        {
            if (!slot.Live) return false;
            slot.Age += dt;
            float t = slot.Age / slot.Seconds;
            if (t >= 1f || (slot.Shape is Shape.Ring or Shape.Turning or Shape.Closing && slot.Follow == null))
            {
                slot.Live = false;
                slot.Follow = null;
                slot.Line.enabled = false;
                return false;
            }
            Draw(in slot, t);
            return true;
        }

        private void Draw(in LineSlot slot, float t)
        {
            Vector3 centre = slot.Follow != null ? slot.Follow.position + slot.At : slot.At;
            LineRenderer line = slot.Line;
            float alpha = Fade(t);
            switch (slot.Shape)
            {
                case Shape.Sweep:
                    // Left to right as seen along the aim.
                    float start = slot.Angle + slot.Span * 0.5f;
                    Arc(line, centre, start, start - slot.Span * EaseOut(math.saturate(t * 2f)), slot.Radius);
                    break;
                case Shape.Thrust:
                    math.sincos(slot.Angle, out float s, out float c);
                    var along = new Vector3(c, 0f, s);
                    Vector3 root = centre + new Vector3(-s, 0f, c) * slot.Span;
                    line.positionCount = 2;
                    line.SetPosition(0, root + along * (slot.Radius * math.saturate(t * 1.5f - 0.5f)));
                    line.SetPosition(1, root + along * (slot.Radius * EaseOut(math.saturate(t * 2f))));
                    break;
                case Shape.Turning:
                    float turn = slot.Angle + t * math.PI;
                    Arc(line, centre, turn, turn + slot.Span, slot.Radius);
                    break;
                case Shape.Closing:
                    Arc(line, centre, 0f, slot.Span * t, slot.Radius);
                    alpha = 0.5f;
                    break;
                case Shape.Mark:
                    Arc(line, centre, 0f, slot.Span, slot.Radius * (0.4f + 0.6f * EaseOut(t)));
                    break;
                default:
                    Arc(line, centre, 0f, slot.Span, slot.Radius);
                    break;
            }
            Color color = slot.Color;
            color.a *= alpha;
            line.startColor = line.endColor = color;
            line.enabled = true;
        }

        private void Arc(LineRenderer line, Vector3 centre, float from, float to, float radius)
        {
            for (int i = 0; i < ArcPoints; i++)
            {
                math.sincos(math.lerp(from, to, i / (float)(ArcPoints - 1)), out float s, out float c);
                points[i] = centre + new Vector3(c * radius, 0f, s * radius);
            }
            line.positionCount = ArcPoints;
            line.SetPositions(points);
        }

        private static float EaseOut(float t) => 1f - (1f - t) * (1f - t);

        private static float Fade(float t) => math.saturate((1f - t) * 3f);

        private void AddLine(Shape shape, Transform follow, Vector3 at, float angle, float span, float radius, float seconds, Color color,
            UiElement element = UiElement.FightLines)
        {
            if (lines.Length == 0 || !(seconds > 0f)) return;
            int index = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                if (!lines[i].Live)
                {
                    index = i;
                    break;
                }
                if (lines[i].Age > lines[index].Age) index = i;
            }
            ref LineSlot slot = ref lines[index];
            slot.Shape = shape;
            slot.Follow = follow;
            slot.At = at;
            slot.Angle = angle;
            slot.Span = span;
            slot.Radius = radius;
            slot.Seconds = seconds;
            UiLook look = UiElements.State.Look(element);
            color.a *= look.Opacity;
            slot.Color = color;
            slot.Line.startWidth = slot.Line.endWidth = lineWidth * look.Scale;
            slot.Age = 0f;
            slot.Live = true;
            enabled = true;
        }

        private int NextLabel(Vector3 at, Color color, float size)
        {
            int index = 0;
            for (int i = 0; i < labels.Length; i++)
            {
                if (!labels[i].Live)
                {
                    index = i;
                    break;
                }
                if (labels[i].Age > labels[index].Age) index = i;
            }
            ref LabelSlot slot = ref labels[index];
            // Blows that land together stand side by side.
            slot.From = at + new Vector3(0f, labelHeight, 0f) + ViewOrientation.YawRotation * new Vector3((index % 3 - 1) * 0.8f, 0f, 0f);
            slot.Age = 0f;
            slot.Live = true;
            UiLook look = UiElements.State.Look(UiElement.DamageNumbers);
            color.a *= look.Opacity;
            slot.Text.fontSize = size * look.Scale;
            slot.Text.color = color;
            slot.Text.transform.position = slot.From;
            slot.Text.gameObject.SetActive(true);
            enabled = true;
            return index;
        }

        private LineRenderer NewLine()
        {
            var go = new GameObject("FightLine");
            go.transform.SetParent(transform, false);
            var line = go.AddComponent<LineRenderer>();
            line.sharedMaterial = material;
            line.useWorldSpace = true;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.startWidth = line.endWidth = lineWidth;
            line.enabled = false;
            return line;
        }

        private TextMeshPro NewLabel()
        {
            var go = new GameObject("FightLabel");
            go.transform.SetParent(transform, false);
            go.SetActive(false);
            var label = go.AddComponent<TextMeshPro>();
            label.richText = false;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.rectTransform.sizeDelta = new Vector2(24f, 4f);
            ViewOrientedTransform.Attach(go, ViewOrientMode.Full);
            return label;
        }
    }
}
