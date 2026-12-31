using UnityEngine;
using UnityEngine.UIElements;

// The price of one good over its buckets: the range of each, the weighted price as a line, volume as bars under them.
public sealed class MarketChart : VisualElement
{
    private const float VolumeShare = 0.25f;
    private const float Padding = 8f;
    private const float AxisWidth = 52f;
    private const float BottomAxis = 20f;
    private const int GridLines = 3;

    private readonly Label _high;
    private readonly Label _low;
    private readonly Label _span;
    private PriceBucket[] _history;

    public MarketChart()
    {
        AddToClassList("market-chart");
        _high = Mark("market-chart__high");
        _low = Mark("market-chart__low");
        _span = Mark("market-chart__span");
        generateVisualContent += Draw;
    }

    public void Show(PriceBucket[] history, float bucketSeconds = 0f)
    {
        _history = history;
        bool traded = MarketView.TryRange(history, out long low, out long high);
        EnableInClassList("market-chart--empty", !traded);
        _high.text = traded ? MarketView.Price(high) : Loc.Get("market.no_trades_yet");
        _low.text = traded ? MarketView.Price(low) : string.Empty;
        _span.text = history != null ? MarketView.TimeSpan(history.Length, bucketSeconds) : string.Empty;
        MarkDirtyRepaint();
    }

    private Label Mark(string style)
    {
        var label = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
        label.AddToClassList(style);
        Add(label);
        return label;
    }

    private void Draw(MeshGenerationContext context)
    {
        Rect area = contentRect;
        float plotLeft = AxisWidth + Padding;
        float plotTop = Padding;
        float width = area.width - plotLeft - Padding;
        float height = area.height - plotTop - BottomAxis - Padding;
        if (width <= 0f || height <= 0f) return;

        var painter = context.painter2D;
        float priceHeight = height * (1f - VolumeShare);
        float bottom = plotTop + height;
        painter.lineWidth = 1f;
        painter.strokeColor = MarketPalette.Grid;
        Line(painter, new Vector2(plotLeft, plotTop), new Vector2(plotLeft, bottom));
        Line(painter, new Vector2(plotLeft, bottom), new Vector2(plotLeft + width, bottom));
        for (int i = 0; i <= GridLines; i++)
        {
            float y = plotTop + priceHeight * i / GridLines;
            Line(painter, new Vector2(plotLeft, y), new Vector2(plotLeft + width, y));
        }

        if (_history == null || _history.Length == 0) return;
        int count = _history.Length;
        long maxVolume = MarketView.MaxVolume(_history);
        float bar = Mathf.Max(width / count - 1f, 1f);
        painter.strokeColor = MarketPalette.Volume;
        painter.lineWidth = bar;
        for (int i = 0; i < count; i++)
        {
            if (_history[i].Volume <= 0) continue;
            float x = plotLeft + width * MarketView.Along(i, count);
            float top = bottom - height * VolumeShare * MarketView.Share(_history[i].Volume, maxVolume);
            Line(painter, new Vector2(x, bottom), new Vector2(x, top));
        }

        if (!MarketView.TryRange(_history, out long low, out long high)) return;
        painter.lineWidth = 1f;
        painter.strokeColor = MarketPalette.Range;
        for (int i = 0; i < count; i++)
        {
            PriceBucket bucket = _history[i];
            if (bucket.Volume <= 0) continue;
            float x = plotLeft + width * MarketView.Along(i, count);
            Line(painter, Point(x, bucket.Min, low, high, plotTop, priceHeight), Point(x, bucket.Max, low, high, plotTop, priceHeight));
        }

        painter.lineWidth = 2f;
        painter.strokeColor = MarketPalette.Price;
        painter.BeginPath();
        bool started = false;
        for (int i = 0; i < count; i++)
        {
            if (_history[i].Price <= 0) continue;
            Vector2 point = Point(plotLeft + width * MarketView.Along(i, count), _history[i].Price, low, high, plotTop, priceHeight);
            if (!started) painter.MoveTo(point);
            // A single price is a short level mark.
            if (!started) painter.LineTo(point + Vector2.right * 2f);
            else painter.LineTo(point);
            started = true;
        }
        painter.Stroke();
    }

    private static Vector2 Point(float x, long price, long low, long high, float top, float height)
        => new(x, top + height * (1f - MarketView.Height(price, low, high)));

    private static void Line(Painter2D painter, Vector2 from, Vector2 to)
    {
        painter.BeginPath();
        painter.MoveTo(from);
        painter.LineTo(to);
        painter.Stroke();
    }
}
