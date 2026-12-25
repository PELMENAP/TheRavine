using System;
using System.Globalization;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.UIElements;

using TheRavine.Base;
using TheRavine.EntityControl;

// The charge that is held now; false when nothing is held any more.
public delegate bool ChargeReader(out StrikeCharge charge);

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

    public UiElement Element { get; private set; }
    public bool Held { get; private set; }
    public bool Drawn { get; private set; }
    public bool IsFree => !Held && !Drawn;
    public ref readonly ChargeCurve Curve => ref _curve;

    private ChargeReader _read;
    private float _stayUntil;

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

    // False when there is nothing more to show.
    public bool Step(float now, float showAfter)
    {
        if (!Held)
        {
            if (Drawn && now < _stayUntil) return true;
            Hide();
            return false;
        }
        if (!_read(out StrikeCharge charge))
        {
            Hide();
            return false;
        }
        if (charge.Held < showAfter) return true;
        // A weapon taken in the middle of the hold changes the curve.
        if (!Drawn || !charge.Curve.Equals(_curve)) Show(charge.Curve);
        Move(charge.Held);
        return true;
    }

    public void End(float held, string number, float stayUntil)
    {
        Held = false;
        Move(held);
        _number.text = number;
        _stayUntil = stayUntil;
    }

    public void Hide()
    {
        Held = false;
        Drawn = false;
        _read = null;
        style.display = DisplayStyle.None;
    }

    private void Show(in ChargeCurve curve)
    {
        UiLook look = UiElements.State.Look(Element);
        style.opacity = look.Opacity;
        UiStyle.Resize(this, look.Scale, Width, Height, 50f, Gap);
        style.display = DisplayStyle.Flex;
        Drawn = true;
        _curve = curve;
        _number.text = string.Empty;
        MarkDirtyRepaint();
    }

    private void Move(float held)
    {
        float x = _curve.seconds > 0f ? math.saturate(held / _curve.seconds) : 0f;
        _mark.style.translate = new Translate(Padding + x * (Width - Padding * 2f), 0f);
    }

    public static string MulText(float mul) => string.Concat("x", mul.ToString("0.00", CultureInfo.InvariantCulture));

    private void Draw(MeshGenerationContext context)
    {
        if (!(_curve.seconds > 0f)) return;
        Painter2D painter = context.painter2D;
        painter.strokeColor = CurveColor;
        painter.lineWidth = 1f;
        painter.BeginPath();
        for (int i = 0; i <= Points; i++)
        {
            float x = i / (float)Points;
            var point = new Vector2(Padding + x * (Width - Padding * 2f), Height - Padding - _curve.Share(x) * (Height - Padding * 2f));
            if (i == 0) painter.MoveTo(point);
            else painter.LineTo(point);
        }
        painter.Stroke();
    }
}
