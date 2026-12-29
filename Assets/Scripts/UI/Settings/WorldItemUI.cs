using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace TheRavine.Base
{
    public sealed class WorldItemUI : MonoBehaviour
    {
        public static async void Read(WorldRegistry registry, string id, Action<WorldState, string> loaded)
        {
            string meta = Loc.Get("worlds.data_unavailable");
            WorldState valid = null;
            try
            {
                if (!WorldRegistry.IsValidWorldName(id) || !await registry.ExistsAsync(id))
                {
                    return;
                }
                var (state, config) = await registry.LoadWorldDataAsync(id);
                if (config == null || state == null) return;
                string date = state.lastSaveTime > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(state.lastSaveTime).ToLocalTime().ToString("dd.MM.yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture)
                    : Loc.Get("worlds.new_world");
                meta = state.lineGeneration > 0 ? Loc.Format("worlds.generation", date, state.lineGeneration) : date;
                meta += $"\n↻ {state.cycleCount} · {Loc.Get("worlds.time_scale")} ×{config.timeScale:0.##}";
                valid = state;
            }
            catch (Exception) { meta = Loc.Get("worlds.load_error"); }
            finally
            {
                loaded(valid, meta);
            }
        }
    }
}
