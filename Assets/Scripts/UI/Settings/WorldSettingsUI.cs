using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;
using Cysharp.Threading.Tasks;
using static TheRavine.Base.SettingsCarousel;

namespace TheRavine.Base
{
    public sealed class WorldSettingsUI : MonoBehaviour
    {
        private readonly int[] _autosaveIntervals = { 0, 15, 30, 60, 120, 300 };
        private readonly string[] _autosaveLabels =
            { "Отключено", "15 сек", "30 сек", "1 мин", "2 мин", "5 мин" };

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

        public void Build(VisualElement parent, Action<string> note, Action<Func<UniTask>> run)
        {
            var controller = ServiceLocator.GetService<WorldSettingsController>();
            var config = controller.Config.CurrentValue;
            var row = Row(parent, "Имя мира");
            var name = UiKit.Input(row, WorldRegistry.MaxWorldNameLength);
            name.value = UiKit.Limit(config.worldName, WorldRegistry.MaxWorldNameLength);
            UiKit.Press(row, "Переименовать", () => run(async () =>
            {
                string next = name.value.Trim();
                if (!WorldRegistry.IsValidWorldName(next)) note("Проверьте имя мира и уберите недопустимые символы");
                else if (!await controller.RenameWorldAsync(next)) note("Имя занято или мир недоступен");
                else note("Имя изменено");
            }));

            var auto = Choice(parent, "Автосохранение", _autosaveIntervals.Length, i => _autosaveLabels[i],
                i => controller.Update(c => c.autosaveInterval = _autosaveIntervals[i]));
            auto(Array.IndexOf(_autosaveIntervals, config.autosaveInterval));
            var names = new[] { "Лёгкая", "Обычная", "Тяжёлая", "Предельная" };
            var difficulty = Choice(parent, "Сложность", names.Length, i => names[i],
                i => controller.Update(c => c.difficulty = (DifficultyLevel)i));
            difficulty((int)config.difficulty);
            var scale = UiKit.Input(Row(parent, "Скорость времени"), 16);
            scale.value = config.timeScale.ToString("F2", CultureInfo.InvariantCulture);
            var count = UiKit.Input(Row(parent, "Максимум существ"), 12);
            count.value = config.maxEntityCount.ToString(CultureInfo.InvariantCulture);
            UiKit.Press(parent, "Применить скорость и численность", () =>
            {
                if (!float.TryParse(scale.value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
                    || !float.IsFinite(value) || !int.TryParse(count.value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int limit))
                {
                    note("Укажите числа для скорости и численности");
                    return;
                }
                controller.Update(c =>
                {
                    c.timeScale = Mathf.Clamp(value, WorldConfiguration.MinTimeScale, WorldConfiguration.MaxTimeScale);
                    c.maxEntityCount = Mathf.Clamp(limit, WorldConfiguration.MinEntityCount, WorldConfiguration.MaxEntityCount);
                });
                scale.value = controller.Config.CurrentValue.timeScale.ToString("F2", CultureInfo.InvariantCulture);
                count.value = controller.Config.CurrentValue.maxEntityCount.ToString(CultureInfo.InvariantCulture);
                note("Параметры применены");
            });
            void Toggle(string title, bool initial, Action<WorldConfiguration, bool> write)
            {
                Action<bool> show = null;
                show = Flag(parent, title, v =>
                {
                    controller.Update(c => write(c, v));
                    show(v);
                });
                show(initial);
            }
            Toggle("Структуры", config.generateStructures, (c, v) => c.generateStructures = v);
            Toggle("Реки", config.generateRivers, (c, v) => c.generateRivers = v);
            foreach (var feature in Features) Toggle(feature.label, feature.read(config), feature.write);
        }
    }
}
