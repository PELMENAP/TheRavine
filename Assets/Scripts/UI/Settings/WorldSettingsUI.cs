using UnityEngine;
using UnityEngine.UI;
using TMPro;
using R3;
using ZLinq;
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;

namespace TheRavine.Base
{
    public class WorldSettingsUI : MonoBehaviour
    {
        [Header("Конфигурация мира")]
        [SerializeField] private TMP_Dropdown autosaveDropdown;
        [SerializeField] private TMP_Dropdown difficultyDropdown;
        [SerializeField] private TMP_InputField timeScaleInput;
        [SerializeField] private TMP_InputField maxEntityCountInput;
        [SerializeField] private TMP_InputField worldNameInput;
        [SerializeField] private Toggle generateStructures;
        [SerializeField] private Toggle generateRivers;
        [SerializeField] private Button saveWorldNameButton;
        [SerializeField] private GameObject panel;
        [SerializeField] private GameObject loadingPanel;

        private WorldSettingsController _controller;
        private WorldRegistry _registry;
        private CompositeDisposable _disposables = new();

        private readonly int[] _autosaveIntervals = { 0, 15, 30, 60, 120, 300 };
        private readonly string[] _autosaveLabels = 
            { "Отключено", "15 сек", "30 сек", "1 мин", "2 мин", "5 мин" };

        private readonly List<(Toggle toggle, Func<WorldConfiguration, bool> read)> _featureToggles = new();

        private static readonly (string label, Func<WorldConfiguration, bool> read, Action<WorldConfiguration, bool> write)[] Features =
        {
            ("Знания колонии", c => c.featureKnowledge, (c, v) => c.featureKnowledge = v),
            ("Деление колоний", c => c.featureFission, (c, v) => c.featureFission = v),
            ("Локусы спаривания", c => c.featureMateLoci, (c, v) => c.featureMateLoci = v),
            ("Источники стресса", c => c.featureStressSources, (c, v) => c.featureStressSources = v),
            ("Социальная разрядка", c => c.featureSocialRelief, (c, v) => c.featureSocialRelief = v),
            ("Заразность стресса", c => c.featureStressContagion, (c, v) => c.featureStressContagion = v),
            ("Стресс игрока", c => c.featurePlayerStress, (c, v) => c.featurePlayerStress = v),
            ("Укрытия", c => c.featureShelters, (c, v) => c.featureShelters = v),
            ("Постройки", c => c.featureBuildings, (c, v) => c.featureBuildings = v),
            ("Экономика", c => c.featureEconomy, (c, v) => c.featureEconomy = v),
            ("Обучение гостей трансплантата", c => c.featureTransplantTrainGuests, (c, v) => c.featureTransplantTrainGuests = v),
            ("Периодическая перезапись генотипа", c => c.featurePeriodicGenotype, (c, v) => c.featurePeriodicGenotype = v),
        };

        private void Start()
        {
            _controller = ServiceLocator.GetService<WorldSettingsController>();
            _registry = ServiceLocator.GetService<WorldRegistry>();

            InitializeControls();
            BindToModel();
        }

        private void InitializeControls()
        {
            SetupAutosaveDropdown();
            SetupDifficultyDropdown();
            SetupInputFields();
            SetupToggles();
            SetupFeatureToggles();

            panel?.SetActive(false);
        }

        private void SetupAutosaveDropdown()
        {
            autosaveDropdown.ClearOptions();
            autosaveDropdown.AddOptions(_autosaveLabels.AsValueEnumerable().ToList());
            autosaveDropdown.onValueChanged.AddListener(index =>
            {
                if (index >= 0 && index < _autosaveIntervals.Length)
                {
                    _controller.Update(c => c.autosaveInterval = _autosaveIntervals[index]);
                }
            });
        }

        private void SetupDifficultyDropdown()
        {
            difficultyDropdown.ClearOptions();
            difficultyDropdown.AddOptions(Enum.GetNames(typeof(DifficultyLevel)).AsValueEnumerable().ToList());
            difficultyDropdown.onValueChanged.AddListener(value =>
                _controller.Update(c => c.difficulty = (DifficultyLevel)value));
        }

        private void SetupInputFields()
        {
            saveWorldNameButton.onClick.AddListener(() =>
            {
                var newName = worldNameInput.text.Trim();
                if (!string.IsNullOrEmpty(newName))
                {
                    _controller.RenameWorldAsync(newName).Forget();
                }
            });

            timeScaleInput.onEndEdit.AddListener(value =>
            {
                if (float.TryParse(value, out float scale))
                {
                    _controller.Update(c => c.timeScale = Mathf.Clamp(scale, WorldConfiguration.MinTimeScale, WorldConfiguration.MaxTimeScale));
                }
            });

            maxEntityCountInput.onEndEdit.AddListener(value =>
            {
                if (int.TryParse(value, out int count))
                {
                    _controller.Update(c => c.maxEntityCount = Mathf.Clamp(count, WorldConfiguration.MinEntityCount, WorldConfiguration.MaxEntityCount));
                }
            });
        }

        private void SetupToggles()
        {
            generateStructures.onValueChanged.AddListener(value =>
                _controller.Update(c => c.generateStructures = value));

            generateRivers.onValueChanged.AddListener(value =>
                _controller.Update(c => c.generateRivers = value));
        }

        private void SetupFeatureToggles()
        {
            foreach (var feature in Features)
            {
                Toggle toggle = Instantiate(generateRivers, generateRivers.transform.parent);
                toggle.onValueChanged.RemoveAllListeners();
                TMP_Text label = toggle.GetComponentInChildren<TMP_Text>(true);
                if (label != null) label.text = feature.label;

                var write = feature.write;
                toggle.onValueChanged.AddListener(value => _controller.Update(c => write(c, value)));
                _featureToggles.Add((toggle, feature.read));
            }
        }

        private void BindToModel()
        {
            _controller.Config
                .Subscribe(UpdateView)
                .AddTo(_disposables);

            _registry.CurrentWorldId
                .Subscribe(worldId => panel?.SetActive(!string.IsNullOrEmpty(worldId)))
                .AddTo(_disposables);

            _registry.IsLoading
                .Subscribe(isLoading => loadingPanel?.SetActive(isLoading))
                .AddTo(_disposables);
        }

        private void UpdateView(WorldConfiguration config)
        {
            if (config == null) return;

            worldNameInput.SetTextWithoutNotify(config.worldName);

            int autosaveIndex = Array.IndexOf(_autosaveIntervals, config.autosaveInterval);
            autosaveDropdown.SetValueWithoutNotify(Mathf.Max(0, autosaveIndex));

            timeScaleInput.SetTextWithoutNotify(config.timeScale.ToString("F2"));
            maxEntityCountInput.SetTextWithoutNotify(config.maxEntityCount.ToString());
            difficultyDropdown.SetValueWithoutNotify((int)config.difficulty);
            generateStructures.SetIsOnWithoutNotify(config.generateStructures);
            generateRivers.SetIsOnWithoutNotify(config.generateRivers);
            foreach (var (toggle, read) in _featureToggles)
                toggle.SetIsOnWithoutNotify(read(config));
        }

        private void OnDestroy() => _disposables?.Dispose();
    }
}