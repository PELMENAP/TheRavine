using UnityEngine;
using UnityEngine.UIElements;

// The price of one good over its buckets: the range of each, the weighted price as a line, volume as bars under them.
public sealed class MarketChart : VisualElement
{
    private const float VolumeShare = 0.25f;
    private const float Padding = 8f;
    private const int GridLines = 3;

    private readonly Label _high;
    private readonly Label _low;
    private PriceBucket[] _history;

    public MarketChart()
    {
        AddToClassList("market-chart");
        _high = Mark("market-chart__high");
        _low = Mark("market-chart__low");
        generateVisualContent += Draw;
    }

    public void Show(PriceBucket[] history)
    {
        _history = history;
        bool traded = MarketView.TryRange(history, out long low, out long high);
        _high.text = traded ? MarketView.Price(high) : Loc.Get("market.no_trades_yet");
        _low.text = traded ? MarketView.Price(low) : string.Empty;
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
        float width = area.width - Padding * 2f;
        float height = area.height - Padding * 2f;
        if (width <= 0f || height <= 0f) return;

        var painter = context.painter2D;
        float priceHeight = height * (1f - VolumeShare);
        painter.lineWidth = 1f;
        painter.strokeColor = MarketPalette.Grid;
        for (int i = 0; i <= GridLines; i++)
        {
            float y = Padding + priceHeight * i / GridLines;
            Line(painter, new Vector2(Padding, y), new Vector2(Padding + width, y));
        }

        if (_history == null || _history.Length == 0) return;
        int count = _history.Length;
        long maxVolume = MarketView.MaxVolume(_history);
        float bar = Mathf.Max(width / count - 1f, 1f);
        painter.strokeColor = MarketPalette.Volume;
        painter.lineWidth = bar;
        float bottom = Padding + height;
        for (int i = 0; i < count; i++)
        {
            if (_history[i].Volume <= 0) continue;
            float x = Padding + width * MarketView.Along(i, count);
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
            float x = Padding + width * MarketView.Along(i, count);
            Line(painter, Point(x, bucket.Min, low, high, priceHeight), Point(x, bucket.Max, low, high, priceHeight));
        }

        painter.lineWidth = 2f;
        painter.strokeColor = MarketPalette.Price;
        painter.BeginPath();
        bool started = false;
        for (int i = 0; i < count; i++)
        {
            if (_history[i].Price <= 0) continue;
            Vector2 point = Point(Padding + width * MarketView.Along(i, count), _history[i].Price, low, high, priceHeight);
            if (!started) painter.MoveTo(point);
            // A single price is a short level mark.
            if (!started) painter.LineTo(point + Vector2.right * 2f);
            else painter.LineTo(point);
            started = true;
        }
        painter.Stroke();
    }

    private static Vector2 Point(float x, long price, long low, long high, float height)
        => new(x, Padding + height * (1f - MarketView.Height(price, low, high)));

    private static void Line(Painter2D painter, Vector2 from, Vector2 to)
    {
        painter.BeginPath();
        painter.MoveTo(from);
        painter.LineTo(to);
        painter.Stroke();
    }
}
