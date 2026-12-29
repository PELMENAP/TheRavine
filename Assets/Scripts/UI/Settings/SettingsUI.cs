using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using UnityEngine.UIElements;
using Cysharp.Threading.Tasks;
using static TheRavine.Base.SettingsCarousel;

namespace TheRavine.Base
{
    public sealed class SettingsUI : MonoBehaviour
    {
        [SerializeField] private float saveDebounceSeconds = 0.5f;

        private GlobalSettingsController _controller;
        private Action<GlobalSettings> _refresh;
        private CancellationTokenSource _saveCts;
        private bool _hasPendingSave;

        private readonly int[] _grassDensityLevels = { 1, 2, 3, 4, 5, 10, 20 };
        private readonly int[] _fpsLevels = { 0, 30, 60, 120 };
        private readonly List<Vector2Int> _resolutions = new();

        public void Build(VisualElement parent)
        {
            if (_controller != null) _controller.Settings.Changed -= _refresh;
            _controller = ServiceLocator.GetService<GlobalSettingsController>();
            parent.AddToClassList("menu-settings");
            var pages = gameObject.AddComponent<SettingsCarousel>().Build(parent, "settings.graphics", "settings.display_and_controls", "settings.sound");
            var graphics = pages[0];
            var display = pages[1];
            var edit = UiKit.PressKey(display, "window.view", () => HudEditor.Open(parent));
            edit.AddToClassList("menu-setting");
            edit.name = "edit-hud";
            var language = Choice(display, "settings.language", Loc.Available.Length, i => Loc.Names[i], i =>
            {
                string code = Loc.Available[i];
                Loc.Set(code);
                _controller.Update(s => s.language = code);
            });
            Loc.Watch(display, () => language(Array.IndexOf(Loc.Available, Loc.Current)));
            bool custom = false;
            var quality = Choice(graphics, "settings.quality", GraphicsOptions.Labels.Count,
                i => GraphicsOptions.Labels[i] + (custom ? " *" : ""), i => _controller.Update(s => s.SelectPreset(GraphicsOptions.FromIndex(i))));
            var shadows = Flag(graphics, "settings.shadows", v => _controller.Update(s => s.enableShadows = v));
            var particles = Flag(graphics, "settings.particles", v => _controller.Update(s => s.enableParticles = v));
            var grass = Flag(graphics, "settings.grass", v => _controller.Update(s => s.enableGrass = v));
            var grassShadow = Flag(graphics, "settings.grass_shadows", v => _controller.Update(s => s.enableGrassShadows = v));
            var density = Choice(graphics, "settings.grass_density", _grassDensityLevels.Length, i => _grassDensityLevels[i].ToString(System.Globalization.CultureInfo.InvariantCulture),
                i => _controller.Update(s => s.grassDensityFactor = _grassDensityLevels[i]));

            foreach (var mode in Screen.resolutions)
            {
                var size = new Vector2Int(mode.width, mode.height);
                if (!_resolutions.Contains(size)) _resolutions.Add(size);
            }
            if (_resolutions.Count == 0) _resolutions.Add(new Vector2Int(Screen.width, Screen.height));
            var resolution = Choice(display, "settings.resolution", _resolutions.Count, i => Loc.Format("settings.size", _resolutions[i].x, _resolutions[i].y),
                i => _controller.Update(s =>
                {
                    s.resolutionWidth = _resolutions[i].x;
                    s.resolutionHeight = _resolutions[i].y;
                }));
            var fps = Choice(display, "settings.frame_rate", _fpsLevels.Length, i => i == 0 ? Loc.Get("settings.unlimited") : _fpsLevels[i].ToString(System.Globalization.CultureInfo.InvariantCulture),
                i => _controller.Update(s => s.targetFps = _fpsLevels[i]));
            var full = Flag(display, "settings.fullscreen", v => _controller.Update(s => s.fullscreen = v));
            var sync = Flag(display, "settings.vertical_sync", v => _controller.Update(s => s.vSync = v));
            var mobile = Flag(display, "settings.touch_controls", v => _controller.Update(s => s.controlType = v ? ControlType.Mobile : ControlType.Personal));
            var master = Volume(pages[2], "settings.master_volume", (s, v) => s.masterVolume = v);
            var music = Volume(pages[2], "settings.music", (s, v) => s.musicVolume = v);
            var effects = Volume(pages[2], "settings.effects", (s, v) => s.sfxVolume = v);
            UiKit.PressKey(parent, "settings.restore_defaults", () => _controller.ResetToDefaultAsync().Forget());

            _refresh = s =>
            {
                language(Array.IndexOf(Loc.Available, Loc.Current));
                custom = s.scale != ScaleChoice.Preset || s.tone != ToneChoice.Preset || s.ambient != AmbientChoice.Preset;
                quality(GraphicsOptions.IndexOf((GraphicsPreset)s.qualityLevel));
                shadows(s.enableShadows);
                particles(s.enableParticles);
                grass(s.enableGrass);
                grassShadow(s.enableGrassShadows);
                density(Array.IndexOf(_grassDensityLevels, s.grassDensityFactor));
                resolution(FindResolutionIndex(s.resolutionWidth, s.resolutionHeight));
                fps(Array.IndexOf(_fpsLevels, s.targetFps));
                full(s.fullscreen);
                sync(s.vSync);
                mobile(s.controlType == ControlType.Mobile);
                master.SetValueWithoutNotify(s.masterVolume);
                music.SetValueWithoutNotify(s.musicVolume);
                effects.SetValueWithoutNotify(s.sfxVolume);
            };
            _controller.Settings.Changed += _refresh;
            _refresh(_controller.Settings.CurrentValue);
        }

        private Slider Volume(VisualElement parent, string title, Action<GlobalSettings, float> setter)
        {
            var slider = UiKit.Add(Row(parent, title), new Slider(0, 1) { showInputField = true }, "menu-volume");
            slider.RegisterValueChangedCallback(change =>
            {
                float value = change.newValue;
                _controller.Update(s => setter(s, value), persist: false);
                ScheduleSave();
            });
            return slider;
        }

        private void ScheduleSave()
        {
            _hasPendingSave = true;
            _saveCts?.Cancel();
            _saveCts?.Dispose();
            _saveCts = new CancellationTokenSource();
            SaveAfterDelayAsync(_saveCts.Token).Forget();
        }

        private async UniTaskVoid SaveAfterDelayAsync(CancellationToken ct)
        {
            bool canceled = await UniTask
                .Delay(TimeSpan.FromSeconds(saveDebounceSeconds), DelayType.UnscaledDeltaTime, cancellationToken: ct)
                .SuppressCancellationThrow();
            if (canceled) return;

            FlushPendingSave();
        }

        private void FlushPendingSave()
        {
            if (!_hasPendingSave) return;
            _hasPendingSave = false;
            _controller.SaveAsync().Forget();
        }

        private int FindResolutionIndex(int width, int height)
        {
            if (width <= 0 || height <= 0)
            {
                width = Screen.width;
                height = Screen.height;
            }

            for (int i = 0; i < _resolutions.Count; i++)
            {
                if (_resolutions[i].x == width && _resolutions[i].y == height) return i;
            }

            return _resolutions.Count - 1;
        }

        private void OnDisable() => FlushPendingSave();

        private void OnDestroy()
        {
            FlushPendingSave();
            _saveCts?.Cancel();
            _saveCts?.Dispose();
            if (_controller != null) _controller.Settings.Changed -= _refresh;
        }
    }
}
