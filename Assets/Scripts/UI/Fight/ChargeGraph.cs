using System;
using System.Globalization;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.UIElements;

using TheRavine.Base;
using TheRavine.EntityControl;

// The charge that is held now; false when nothing is held any more.
public delegate bool ChargeReader(out StrikeCharge charge);
// The jump charge that is held now; false when nothing is held any more.
public delegate bool JumpChargeReader(out JumpCharge charge);

// The curve of a charge with the moment of the hold on it. The curve is drawn once per hold, only the mark moves.
public sealed class ChargeGraph : VisualElement
{
    public const float Width = 96f, Height = 48f;

    private const float Padding = 4f;
    private const float Gap = 4f;
    private const int Points = 64;
    // --ravine-ink-secondary
    private static readonly Color CurveColor = new(0.639f, 0.627f, 0.58f, 1f);

    private readonly VisualElement _mark;
    private readonly Label _number;
    private ChargeCurve _curve;
    private AnimationCurve _jumpCurve;
    private float _duration;
    private float _jumpPeak = 1f;

    public UiElement Element { get; private set; }
    public bool Held { get; private set; }
    public bool Drawn { get; private set; }
    public bool IsFree => !Held && !Drawn;
    public ref readonly ChargeCurve Curve => ref _curve;

    private ChargeReader _read;
    private JumpChargeReader _readJump;
    private float _stayUntil, _released, _opacity;
    private int _detail;

    public ChargeGraph()
    {
        pickingMode = PickingMode.Ignore;
        AddToClassList("charge");
        _mark = new VisualElement { pickingMode = PickingMode.Ignore };
        _mark.AddToClassList("charge-mark");
        Add(_mark);
        _number = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
        _number.AddToClassList("charge-number");
        Add(_number);
        generateVisualContent += Draw;
        Hide();
    }

    public void Begin(UiElement element, ChargeReader read)
    {
        Hide();
        Element = element;
        _read = read;
        Held = true;
    }

    public void BeginJump(UiElement element, JumpChargeReader read)
    {
        Hide();
        Element = element;
        _readJump = read;
        Held = true;
    }

    // False when there is nothing more to show.
    public bool Step(float now, float showAfter)
    {
        if (!Held)
        {
            if (Drawn && now < _stayUntil)
            {
                style.opacity = _opacity * math.saturate((_stayUntil - now) / (_stayUntil - _released));
                return true;
            }
            Hide();
            return false;
        }
        if (_readJump != null) return StepJump(showAfter);
        if (!_read(out StrikeCharge charge))
        {
            Hide();
            return false;
        }
        if (charge.Held < showAfter) return true;
        // A weapon taken in the middle of the hold changes the curve.
        if (!Drawn || _jumpCurve != null || !charge.Curve.Equals(_curve)) ShowStrike(charge.Curve);
        Move(charge.Held);
        return true;
    }

    private bool StepJump(float showAfter)
    {
        if (!_readJump(out JumpCharge charge) || charge.Curve == null)
        {
            Hide();
            return false;
        }
        if (charge.Held < showAfter) return true;
        if (!Drawn || !ReferenceEquals(_jumpCurve, charge.Curve) || _duration != charge.Seconds) ShowJump(charge.Curve, charge.Seconds);
        Move(charge.Held);
        return true;
    }

    public float ReleaseMul(float held)
    {
        if (_jumpCurve != null)
        {
            float t = _duration > 0f ? math.saturate(held / _duration) : 0f;
            return math.max(0f, _jumpCurve.Evaluate(t));
        }
        var rules = SimulationRules.Active;
        return Mathf.Lerp(rules.ChargeMinMul, rules.ChargeMaxMul, _curve.ShareAfter(held));
    }

    public void End(float held, string number, float stayUntil)
    {
        Held = false;
        Move(held);
        _number.text = number;
        _stayUntil = stayUntil;
        _released = Time.unscaledTime;
    }

    public void Hide()
    {
        Held = false;
        Drawn = false;
        _read = null;
        _readJump = null;
        _jumpCurve = null;
        _duration = 0f;
        _jumpPeak = 1f;
        style.display = DisplayStyle.None;
    }

    private void ShowBox()
    {
        UiLook look = UiElements.State.Look(Element);
        _detail = HudEditor.Timing;
        _opacity = look.Opacity;
        style.opacity = _opacity;
        UiStyle.Resize(this, look.Scale, Width, Height, 50f, Gap);
        style.display = DisplayStyle.Flex;
        Drawn = true;
        _number.text = string.Empty;
        MarkDirtyRepaint();
    }

    private void ShowStrike(in ChargeCurve curve)
    {
        _jumpCurve = null;
        _curve = curve;
        _duration = curve.seconds;
        ShowBox();
    }

    private void ShowJump(AnimationCurve curve, float seconds)
    {
        _jumpCurve = curve;
        _duration = seconds;
        float peak = 0f;
        for (int i = 0; i <= Points; i++)
        {
            float y = curve.Evaluate(i / (float)Points);
            if (y > peak) peak = y;
        }
        _jumpPeak = peak > 1e-3f ? peak : 1f;
        ShowBox();
    }

    private void Move(float held)
    {
        float x = _duration > 0f ? math.saturate(held / _duration) : 0f;
        if (_detail == 0)
        {
            _mark.style.translate = new Translate(Width / 2f, 0f);
            _mark.style.backgroundColor = Share(x) >= 0.9f ? SlavicMotifs.Palette.Gold : CurveColor;
            return;
        }
        _mark.style.backgroundColor = SlavicMotifs.Palette.Bone;
        _mark.style.translate = new Translate(Padding + x * (Width - Padding * 2f), 0f);
    }

    public static string MulText(float mul) => string.Concat("x", mul.ToString("0.00", CultureInfo.InvariantCulture));

    private float Share(float x) => _jumpCurve != null ? math.saturate(_jumpCurve.Evaluate(x) / _jumpPeak) : _curve.Share(x);

    private void Draw(MeshGenerationContext context)
    {
        if (!(_duration > 0f)) return;
        Painter2D painter = context.painter2D;
        if (_detail == 0) return;
        if (_detail == 1)
        {
            painter.lineWidth = 6f;
            for (int i = 0; i < Points; i++)
            {
                float dx = (Width - Padding * 2f) / Points;
                painter.strokeColor = Share(i / (float)Points) >= 0.9f ? SlavicMotifs.Palette.Gold : CurveColor;
                painter.BeginPath();
                painter.MoveTo(new Vector2(Padding + i * dx, Height / 2));
                painter.LineTo(new Vector2(Padding + (i + 1) * dx, Height / 2));
                painter.Stroke();
            }
            return;
        }
        painter.strokeColor = CurveColor;
        painter.lineWidth = 1f;
        painter.BeginPath();
        for (int i = 0; i <= Points; i++)
        {
            float x = i / (float)Points;
            float share = Share(x);
            var point = new Vector2(Padding + x * (Width - Padding * 2f), Height - Padding - share * (Height - Padding * 2f));
            if (i == 0) painter.MoveTo(point);
            else painter.LineTo(point);
        }
        painter.Stroke();
    }
}
