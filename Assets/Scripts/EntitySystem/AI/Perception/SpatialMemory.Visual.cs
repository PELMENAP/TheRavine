#if UNITY_EDITOR
using Unity.Mathematics;
using UnityEngine;
using UnityEditor;

namespace TheRavine.EntitySystem.AI.Perception
{
    public sealed partial class SpatialMemory
    {
        [System.Flags]
        public enum Layers
        {
            Regions = 1, Danger = 2, Transitions = 4, Resources = 8, Route = 16, Frontier = 32, Legend = 64
        }

        public void Draw(Layers layers, Vector3 self)
        {
            if (_disposed || layers == 0) return;
            Color previous = Gizmos.color;
            Vector3 Point(float2 p) => new Vector3(p.x, self.y, p.y);
            Vector3 Center(int2 k) => Point(((float2)k + 0.5f) * _size);
            float min = SimulationRules.Frame.SpatialMinConfidence;
            if ((layers & (Layers.Regions | Layers.Danger | Layers.Transitions)) != 0)
                for (int i = 0; i < Count; i++)
                {
                    int2 key = Cell(i);
                    Vector3 p = Point(_cells[i].Anchor);
                    float confidence = Confidence(i);
                    if ((layers & Layers.Regions) != 0 && math.max(confidence, Terrain(i)) >= min)
                    {
                        Gizmos.color = Color.Lerp(Color.gray, Color.cyan, confidence);
                        Gizmos.DrawWireCube(Center(key), new Vector3(_size, 0f, _size));
                        Handles.Label(p, confidence.ToString("P0"));
                    }
                    if ((layers & Layers.Danger) != 0 && Risk(i) >= min)
                    {
                        Gizmos.color = Color.red;
                        Gizmos.DrawWireSphere(p, Risk(i) * _size * 0.5f);
                    }
                    if ((layers & Layers.Transitions) == 0 || !Usable(key, out _)) continue;
                    for (int d = 0; d < 8; d++)
                    {
                        int2 delta = Offset(d);
                        if (!Usable(key + delta, out int j) || !Edge(i, j, delta, out _)) continue;
                        Gizmos.color = Link(i, delta) >= min ? Color.green : Color.yellow;
                        Gizmos.DrawLine(p, Vector3.Lerp(p, Point(_cells[j].Anchor), 0.46f));
                    }
                }
            if ((layers & Layers.Transitions) != 0)
                for (int i = 0; i < _failureCount; i++)
                {
                    var f = _failures[i];
                    if (Block(f.From, f.To) < min) continue;
                    Gizmos.color = f.Obstacle ? Color.red : Color.magenta;
                    Gizmos.DrawLine(Center(f.From), Vector3.Lerp(Center(f.From), Center(f.To), 0.5f));
                }
            if ((layers & Layers.Resources) != 0)
                for (int i = 0; i < _placeCount; i++)
                {
                    var p = _places[i];
                    float confidence = Value(in p);
                    if (confidence >= min) Handles.Label(Point(p.Position) + Vector3.up, $"{p.Type} {confidence:P0}");
                }
            if ((layers & Layers.Route) != 0 && _travelling)
            {
                Gizmos.color = Color.white;
                Vector3 last = self;
                for (int i = _length - 1; i >= 0; i--)
                {
                    Vector3 next = Point(_cells[_path[i]].Anchor);
                    Gizmos.DrawLine(last, next);
                    Gizmos.DrawSphere(next, 0.15f);
                    last = next;
                }
                Gizmos.DrawWireSphere(Point(_destination), 0.5f);
            }
            if ((layers & Layers.Frontier) != 0 && HasFrontier)
            {
                Gizmos.color = Color.blue;
                Gizmos.DrawWireSphere(Point(Frontier), 1f);
                Handles.Label(Point(Frontier), "Frontier");
            }
            if ((layers & Layers.Legend) != 0)
            {
                string state = Queued ? "queued" : Searching ? "searching" : _length > 0 ? "following"
                    : !_travelling ? "idle" : _exploring ? "exploring" : "local";
                Handles.Label(self + Vector3.up * 2f, $"{state} · {Count}/{Capacity} ({Reserved} reserved) · here {Familiarity:P0}\n"
                    + $"{_length} steps · {_failureCount} recent failures · {FailedMoves} total\n"
                    + "green crossed · yellow uncertain · red obstacle/risk · magenta delay · white route");
            }
            Gizmos.color = previous;
        }
    }
}
#endif
