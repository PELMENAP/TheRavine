using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace TheRavine.Base
{
    public sealed class WorldItemUI : MonoBehaviour
    {
        public static void Read(WorldRegistry registry, string id, Action<WorldState, string> loaded)
            => Read(registry, id, (state, _, meta) => loaded(state, meta));

        public static string FormatMeta(WorldState state, WorldConfiguration config)
        {
            string date = state.lastSaveTime > 0
                ? DateTimeOffset.FromUnixTimeSeconds(state.lastSaveTime).ToLocalTime().ToString("dd.MM.yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture)
                : Loc.Get("worlds.new_world");
            string meta = state.lineGeneration > 0 ? Loc.Format("worlds.generation", date, state.lineGeneration) : date;
            string cycles = Loc.Format("worlds.cycles", state.cycleCount);
            return config != null
                ? $"{meta}\n{cycles} · {Loc.Get("worlds.time_scale")} ×{config.timeScale:0.##}"
                : $"{meta}\n{cycles}";
        }

        public static async void Read(WorldRegistry registry, string id, Action<WorldState, WorldConfiguration, string> loaded)
        {
            string meta = Loc.Get("worlds.data_unavailable");
            WorldState valid = null;
            WorldConfiguration validConfig = null;
            try
            {
                if (!WorldRegistry.IsValidWorldName(id) || !await registry.ExistsAsync(id))
                {
                    return;
                }
                var (state, config) = await registry.LoadWorldDataAsync(id);
                if (config == null || state == null) return;
                meta = FormatMeta(state, config);
                valid = state;
                validConfig = config;
            }
            catch (Exception) { meta = Loc.Get("worlds.load_error"); }
            finally
            {
                loaded(valid, validConfig, meta);
            }
        }
    }
}
