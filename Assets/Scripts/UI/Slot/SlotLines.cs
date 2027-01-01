using UnityEngine;
using UnityEngine.UIElements;

// The winning line over the grid, through the cells that pay.
public sealed class SlotLines : VisualElement
{
    // --ravine-reticle-active
    private static readonly Color LineColor = new(0.949f, 0.929f, 0.878f, 1f);
    private const float LineWidth = 2f;

    private int _line = -1;
    private int _run;

    public SlotLines()
    {
        AddToClassList("slot-lines");
        pickingMode = PickingMode.Ignore;
        generateVisualContent += Draw;
    }

    public void Show(int line, int run)
    {
        if (_line == line && _run == run) return;
        _line = line;
        _run = run;
        MarkDirtyRepaint();
    }

    private void Draw(MeshGenerationContext context)
    {
        if (_line < 0 || _run < 2) return;
        Rect area = contentRect;
        var cell = new Vector2(area.width / SlotLaw.Reels, area.height / SlotLaw.Rows);
        Painter2D painter = context.painter2D;
        painter.lineWidth = LineWidth;
        painter.strokeColor = LineColor;
        painter.BeginPath();
        for (int reel = 0; reel < _run; reel++)
        {
            int at = SlotLaw.CellOf(_line, reel);
            var centre = new Vector2((reel + 0.5f) * cell.x, (at / SlotLaw.Reels + 0.5f) * cell.y);
            if (reel == 0) painter.MoveTo(centre);
            else painter.LineTo(centre);
        }
        painter.Stroke();
    }
}
