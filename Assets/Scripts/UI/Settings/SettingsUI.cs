using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using UnityEngine.UIElements;
using R3;
using Cysharp.Threading.Tasks;
using static TheRavine.Base.SettingsCarousel;

namespace TheRavine.Base
{
    public sealed class SettingsUI : MonoBehaviour
    {
        [SerializeField] private GameObject profiler;
        [SerializeField] private float saveDebounceSeconds = 0.5f;

        private GlobalSettingsController _controller;
        private CompositeDisposable _disposables = new();
        private CancellationTokenSource _saveCts;
        private bool _hasPendingSave;

        private readonly int[] _grassDensityLevels = { 1, 2, 3, 4, 5, 10, 20 };
        private readonly int[] _fpsLevels = { 0, 30, 60, 120 };
        private readonly List<Vector2Int> _resolutions = new();

        public void Build(VisualElement parent)
        {
            _controller = ServiceLocator.GetService<GlobalSettingsController>();
            var pages = gameObject.AddComponent<SettingsCarousel>().Build(parent, "Графика", "Экран и управление", "Звук");
            var graphics = pages[0];
            var display = pages[1];
            bool custom = false;
            var quality = Choice(graphics, "Качество", GraphicsOptions.Labels.Count,
                i => GraphicsOptions.Labels[i] + (custom ? " *" : ""), i => _controller.Update(s => s.SelectPreset(GraphicsOptions.FromIndex(i))));
            var shadows = Flag(graphics, "Тени", v => _controller.Update(s => s.enableShadows = v));
            var particles = Flag(graphics, "Частицы", v => _controller.Update(s => s.enableParticles = v));
            var grass = Flag(graphics, "Трава", v => _controller.Update(s => s.enableGrass = v));
            var grassShadow = Flag(graphics, "Тени травы", v => _controller.Update(s => s.enableGrassShadows = v));
            var density = Choice(graphics, "Плотность травы", _grassDensityLevels.Length, i => _grassDensityLevels[i].ToString(),
                i => _controller.Update(s => s.grassDensityFactor = _grassDensityLevels[i]));

            foreach (var mode in Screen.resolutions)
            {
                var size = new Vector2Int(mode.width, mode.height);
                if (!_resolutions.Contains(size)) _resolutions.Add(size);
            }
            if (_resolutions.Count == 0) _resolutions.Add(new Vector2Int(Screen.width, Screen.height));
            var resolution = Choice(display, "Разрешение", _resolutions.Count, i => $"{_resolutions[i].x} × {_resolutions[i].y}",
                i => _controller.Update(s =>
                {
                    s.resolutionWidth = _resolutions[i].x;
                    s.resolutionHeight = _resolutions[i].y;
                }));
            var fps = Choice(display, "Кадров в секунду", _fpsLevels.Length, i => i == 0 ? "Без лимита" : _fpsLevels[i].ToString(),
                i => _controller.Update(s => s.targetFps = _fpsLevels[i]));
            var full = Flag(display, "Полный экран", v => _controller.Update(s => s.fullscreen = v));
            var sync = Flag(display, "Вертикальная синхронизация", v => _controller.Update(s => s.vSync = v));
            var mobile = Flag(display, "Сенсорное управление", v => _controller.Update(s => s.controlType = v ? ControlType.Mobile : ControlType.Personal));
            var master = Volume(pages[2], "Общая громкость", (s, v) => s.masterVolume = v);
            var music = Volume(pages[2], "Музыка", (s, v) => s.musicVolume = v);
            var effects = Volume(pages[2], "Эффекты", (s, v) => s.sfxVolume = v);
            UiKit.Press(parent, "Восстановить настройки", () => _controller.ResetToDefaultAsync().Forget());

            _controller.Settings.Subscribe(s =>
            {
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
                if (profiler != null) profiler.SetActive(s.enableProfiling);
            }).AddTo(_disposables);
        }

        private Slider Volume(VisualElement parent, string title, Action<GlobalSettings, float> setter)
        {
            var slider = UiKit.Add(Row(parent, title), new Slider(0, 1), "menu-volume");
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
            _disposables?.Dispose();
        }
    }
}
