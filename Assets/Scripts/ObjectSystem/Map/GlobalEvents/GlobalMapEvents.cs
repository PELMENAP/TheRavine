using System;
using UnityEngine;
using TheRavine.Base;
using TheRavine.ObjectControl;

namespace TheRavine.Generator
{
    public sealed class GlobalMapEvents : IDisposable
    {
        private IMapEvent[] _events = new IMapEvent[4];
        private int _count;
        private static readonly int SeasonId         = Shader.PropertyToID("_Season");
        private static readonly int WinterTintId     = Shader.PropertyToID("_WinterTint");
        private const double SeasonPublishInterval = 1d;

        private readonly Camera[] _cameraBuffer = new Camera[8];
        private Camera _camera;
        private double _nextSeasonPublish;
        private readonly bool _render = GraphicsDeviceAvailability.HasDevice;
        private bool _disposed;

        public MapEventRules Rules { get; }
        public IMapSeason Season { get; set; }
        public WeatherEvent Weather { get; }
        public FireEvent Fire { get; }
        public WildWindEvent Wind { get; }

        public GlobalMapEvents(MapGenerator map, ObjectInfoRegistry registry, RandomTickService ticks,
            MapEventRules rules, FireViewSettings fireView, WildWindViewSettings windView, WeatherViewSettings weatherView)
        {
            Rules = rules;
            if (rules.weather != null)
            {
                Weather = new WeatherEvent(this, map, rules.weather);
                Add(Weather);
                if (_render && weatherView != null && weatherView.enabled) Weather.AttachView(WeatherView.TryCreate(Weather, map, weatherView));
            }

            Fire = new FireEvent(this, map, registry, rules.fire);
            ticks.Register(Fire);
            Add(Fire);
            if (_render && fireView != null && fireView.enabled) Fire.AttachView(FireView.TryCreate(Fire, map, fireView));

            if (map.Ravine.IsFlat || rules.wildWind == null) return;
            Wind = new WildWindEvent(map, rules.wildWind);
            Add(Wind);
            if (_render) Wind.AttachView(WildWindView.TryCreate(Wind, windView));
        }

        public void Add(IMapEvent mapEvent)
        {
            if (mapEvent == null || _disposed) return;
            if (_count == _events.Length) Array.Resize(ref _events, _count * 2);
            _events[_count++] = mapEvent;
        }

        public float SeasonValue(double time) => Season != null ? Season.Value(time) : 0f;
        public bool IsWinter(double time) => Season != null && Season.IsWinter(time);

        public void Tick()
        {
            if (_disposed) return;

            if (WorldAuthority.IsAuthority)
            {
                double now = SimulationClock.TimeD;
                float dt = SimulationClock.DeltaTime;
                for (int i = 0; i < _count; i++) _events[i].Step(now, dt);
            }

            if (!_render) return;
            PublishSeason();

            if (_camera == null) _camera = FindCamera();
            for (int i = 0; i < _count; i++) _events[i].Render(_camera);
        }

        private Camera FindCamera()
        {
            Camera main = Camera.main;
            if (main != null) return main;

            int n = Camera.GetAllCameras(_cameraBuffer);
            Camera best = null;
            for (int i = 0; i < n; i++)
            {
                Camera c = _cameraBuffer[i];
                if (c == null || !c.isActiveAndEnabled || c.cameraType != CameraType.Game || c.targetTexture != null) continue;
                if (best == null || c.depth > best.depth) best = c;
            }
            System.Array.Clear(_cameraBuffer, 0, n);
            return best;
        }

        private void PublishSeason()
        {
            if (Season == null) return;

            double now = SimulationClock.TimeD;
            if (now < _nextSeasonPublish) return;
            _nextSeasonPublish = now + SeasonPublishInterval;

            Shader.SetGlobalFloat(SeasonId, Season.Value(now));
            Shader.SetGlobalFloat(WinterTintId, Season.WinterTint(now));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            for (int i = 0; i < _count; i++) _events[i].Dispose();
            Array.Clear(_events, 0, _count);
            _count = 0;
            Season = null;
            if (!_render) return;
            Shader.SetGlobalFloat(SeasonId, 0f);
            Shader.SetGlobalFloat(WinterTintId, 0f);
            _camera = null;
        }
    }
}
