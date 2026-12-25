using System;
using System.Globalization;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.UIElements;

// The curve of a blow with the moment of the hold on it. The curve is drawn once per blow, only the mark moves.
public sealed class ChargeGraph : VisualElement
{
    public const float Width = 96f, Height = 48f;

    private const float Padding = 4f;
    private const int Points = 64;
    // --ravine-ink-secondary
    private static readonly Color CurveColor = new(0.639f, 0.627f, 0.58f, 1f);

    private readonly VisualElement _mark;
    private readonly Label _number;
    private ChargeCurve _curve;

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
    }

    public void Begin(in ChargeCurve curve)
    {
        _curve = curve;
        _number.text = string.Empty;
        Move(0f);
        MarkDirtyRepaint();
    }

    public void Move(float held)
    {
        float x = _curve.seconds > 0f ? math.saturate(held / _curve.seconds) : 0f;
        _mark.style.translate = new Translate(Padding + x * (Width - Padding * 2f), 0f);
    }

    public void End(string number) => _number.text = number;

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
