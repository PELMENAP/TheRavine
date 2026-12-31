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
            { "worlds.disabled", "worlds.s_2", "worlds.s", "worlds.min_3", "worlds.min_2", "worlds.min" };

        private static readonly (string label, Func<WorldConfiguration, bool> read, Action<WorldConfiguration, bool> write)[] Features =
        {
            ("worlds.colony_knowledge", c => c.featureKnowledge, (c, v) => c.featureKnowledge = v),
            ("worlds.colony_splitting", c => c.featureFission, (c, v) => c.featureFission = v),
            ("worlds.mating_loci", c => c.featureMateLoci, (c, v) => c.featureMateLoci = v),
            ("worlds.stress_sources", c => c.featureStressSources, (c, v) => c.featureStressSources = v),
            ("worlds.social_relief", c => c.featureSocialRelief, (c, v) => c.featureSocialRelief = v),
            ("worlds.stress_contagion", c => c.featureStressContagion, (c, v) => c.featureStressContagion = v),
            ("worlds.player_stress", c => c.featurePlayerStress, (c, v) => c.featurePlayerStress = v),
            ("worlds.shelters", c => c.featureShelters, (c, v) => c.featureShelters = v),
            ("worlds.buildings", c => c.featureBuildings, (c, v) => c.featureBuildings = v),
            ("worlds.economy", c => c.featureEconomy, (c, v) => c.featureEconomy = v),
            ("worlds.train_transplant_guests", c => c.featureTransplantTrainGuests, (c, v) => c.featureTransplantTrainGuests = v),
            ("worlds.periodic_genotype_overwrite", c => c.featurePeriodicGenotype, (c, v) => c.featurePeriodicGenotype = v),
        };

        public void Build(VisualElement parent, Action<string> note, Action<Func<UniTask>> run)
        {
            var controller = ServiceLocator.GetService<WorldSettingsController>();
            var config = controller.Config.CurrentValue;
            void Apply(Action<WorldConfiguration> change) => run(async () =>
            {
                bool saved = await controller.UpdateAsync(change);
                note(Loc.Get(saved ? "worlds.settings_applied" : "pause.could_not_save_world"));
            });
            var row = Row(parent, "worlds.world_name");
            var name = UiKit.Input(row, WorldRegistry.MaxWorldNameLength);
            name.value = UiKit.Limit(config.worldName, WorldRegistry.MaxWorldNameLength);
            UiKit.PressKey(row, "worlds.rename", () => run(async () =>
            {
                string next = name.value.Trim();
                if (!WorldRegistry.IsValidWorldName(next)) note(Loc.Get("worlds.remove_invalid_characters_from_the_world"));
                else if (!await controller.RenameWorldAsync(next)) note(Loc.Get("worlds.name_taken_or_world_unavailable"));
                else note(Loc.Get("worlds.name_changed"));
                name.SetValueWithoutNotify(controller.Config.CurrentValue.worldName);
            }));

            var auto = Choice(parent, "worlds.autosave", _autosaveIntervals.Length, i => Loc.Get(_autosaveLabels[i]),
                i => Apply(c => c.autosaveInterval = _autosaveIntervals[i]));
            auto(Array.IndexOf(_autosaveIntervals, config.autosaveInterval));
            var names = new[] { "worlds.easy", "worlds.normal", "worlds.hard", "worlds.extreme" };
            var difficulty = Choice(parent, "worlds.difficulty", names.Length, i => Loc.Get(names[i]),
                i => Apply(c => c.difficulty = (DifficultyLevel)i));
            difficulty((int)config.difficulty);
            var scale = UiKit.Input(Row(parent, "worlds.time_scale"), 16);
            scale.value = Loc.Format("worlds.speed", config.timeScale);
            var speed = UiKit.Add(parent, new Slider(WorldConfiguration.MinTimeScale, WorldConfiguration.MaxTimeScale), "menu-volume");
            speed.SetValueWithoutNotify(config.timeScale);
            speed.RegisterValueChangedCallback(e => scale.SetValueWithoutNotify(Loc.Format("worlds.speed", e.newValue)));
            scale.RegisterValueChangedCallback(e =>
            {
                if (float.TryParse(e.newValue.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
                    && float.IsFinite(value)) speed.SetValueWithoutNotify(value);
            });
            var population = Row(parent, "worlds.creature_limit");
            var count = UiKit.Input(population, 12);
            void Step(int delta)
            {
                if (!int.TryParse(count.value, out int limit)) { note(Loc.Get("worlds.enter_numbers_for_speed_and_population")); return; }
                count.value = Math.Clamp((long)limit + delta, WorldConfiguration.MinEntityCount, WorldConfiguration.MaxEntityCount)
                    .ToString(CultureInfo.InvariantCulture);
            }
            UiKit.Press(population, "−", () => Step(-1));
            UiKit.Press(population, "+", () => Step(1));
            count.value = Loc.Format("worlds.limit", config.maxEntityCount);
            UiKit.PressKey(parent, "worlds.apply_speed_and_population", () =>
            {
                if (!float.TryParse(scale.value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
                    || !float.IsFinite(value) || !int.TryParse(count.value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int limit))
                {
                    note(Loc.Get("worlds.enter_numbers_for_speed_and_population"));
                    return;
                }
                Apply(c =>
                {
                    c.timeScale = Mathf.Clamp(value, WorldConfiguration.MinTimeScale, WorldConfiguration.MaxTimeScale);
                    c.maxEntityCount = Mathf.Clamp(limit, WorldConfiguration.MinEntityCount, WorldConfiguration.MaxEntityCount);
                });
                scale.value = Loc.Format("worlds.speed", controller.Config.CurrentValue.timeScale);
                count.value = Loc.Format("worlds.limit", controller.Config.CurrentValue.maxEntityCount);

            });
            void Toggle(string title, bool initial, Action<WorldConfiguration, bool> write)
            {
                Action<bool> show = null;
                show = Flag(parent, title, v =>
                {
                    Apply(c => write(c, v));
                    show(v);
                });
                show(initial);
            }
            Toggle("worlds.structures", config.generateStructures, (c, v) => c.generateStructures = v);
            Toggle("worlds.rivers", config.generateRivers, (c, v) => c.generateRivers = v);
            foreach (var feature in Features) Toggle(feature.label, feature.read(config), feature.write);
        }
    }
}
