using UnityEngine;
using UnityEngine.UIElements;

namespace TheRavine.Inventory
{
    public sealed class SeasonWheel : VisualElement
    {
        private readonly IVisualElementScheduledItem motion;
        private int season = -1, revision = -1;
        private float start, angle, reveal;
        private bool moving, full;

        public SeasonWheel()
        {
            pickingMode = PickingMode.Ignore;
            AddToClassList("season-wheel");
            generateVisualContent += Draw;
            motion = schedule.Execute(Animate).Every(16);
            motion.Pause();
            schedule.Execute(Sample).Every(400);
            RegisterCallback<AttachToPanelEvent>(_ =>
            {
                UiFocus.Changed += Interrupt;
                season = -1;
                Sample();
            });
            RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                UiFocus.Changed -= Interrupt;
                Stop();
            });
        }

        private void Interrupt()
        {
            season = -1;
            Stop();
            Sample();
        }

        private void Sample()
        {
            int next = SlavicMotifs.CurrentSeason;
            int version = SlavicMotifs.SeasonRevision;
            UiKit.Show(this, next >= 0 && UiFocus.Free);
            if (next == season && revision == version) return;
            bool turn = revision == version && !moving && SlavicMotifs.NextQuarter(season, next)
                && UiFocus.Free && !ChargePanel.InCombat && !HudEditor.Reduced;
            season = next;
            revision = version;
            Stop();
            if (!turn) return;
            start = Time.unscaledTime;
            moving = true;
            motion.Resume();
        }

        private void Stop()
        {
            motion.Pause();
            moving = full = false;
            angle = -90f * season;
            reveal = 0;
            MarkDirtyRepaint();
        }

        public void Succession()
        {
            if (season < 0 || !UiFocus.Free || ChargePanel.InCombat || HudEditor.Reduced || moving) return;
            start = Time.unscaledTime;
            moving = true;
            full = true;
            motion.Resume();
        }

        private void Animate()
        {
            float t = Time.unscaledTime - start;
            if (t >= 3 || !UiFocus.Free || ChargePanel.InCombat || revision != SlavicMotifs.SeasonRevision)
            {
                Stop();
                return;
            }
            reveal = Mathf.SmoothStep(0, 1, Mathf.Min(t / 0.5f, (3 - t) / 0.75f));
            angle = -90f * season + (full ? 360 : 90) * (1 - Mathf.SmoothStep(0, 1, (t - 0.45f) / 1.65f));
            MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext context)
        {
            if (season < 0) return;
            var p = context.painter2D;
            Vector2 c = new(contentRect.center.x, Mathf.Lerp(21, full ? 104 : 78, reveal));
            float radius = Mathf.Lerp(18, 92, reveal);
            p.fillColor = SlavicMotifs.Palette.Obsidian;
            p.BeginPath();
            p.Arc(c, radius, 0, 360);
            p.Fill();
            if (reveal < 0.15f)
            {
                SlavicMotifs.DrawSeason(p, c, season, 0, 0.85f);
                return;
            }
            p.strokeColor = SlavicMotifs.Palette.Gold;
            p.lineWidth = 1.5f;
            p.BeginPath();
            p.Arc(c, radius - 4, 0, 360);
            p.Stroke();
            p.BeginPath();
            p.MoveTo(c - Vector2.up * radius);
            p.LineTo(c + Vector2.up * radius);
            for (int i = 0; i < 4; i++)
            {
                float a = (angle + i * 90 + 45) * Mathf.Deg2Rad;
                p.MoveTo(c);
                p.LineTo(c + new Vector2(Mathf.Sin(a), -Mathf.Cos(a)) * (radius - 4));
            }
            p.Stroke();
            p.BeginPath();
            p.Arc(c, 6, 0, 360);
            p.Stroke();
            for (int i = 0; i < 4; i++)
            {
                float degrees = angle + i * 90;
                float a = degrees * Mathf.Deg2Rad;
                var pos = c + new Vector2(Mathf.Sin(a), -Mathf.Cos(a)) * (radius * 0.65f);
                SlavicMotifs.DrawSeason(p, pos, i, degrees, reveal * 1.35f);
            }
            if (reveal > 0.7f)
                for (int s = -1; s <= 1; s += 2)
                    SlavicMotifs.DrawSeason(p, c + new Vector2(s * (radius + 18), 0), season, s * 65, (reveal - 0.7f) * 3);
        }
    }
}
