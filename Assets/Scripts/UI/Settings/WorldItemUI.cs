using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace TheRavine.Base
{
    public sealed class WorldItemUI : MonoBehaviour
    {
        public static async void AddRow(VisualElement parent, WorldRegistry registry, string id,
            Action enter, Action edit, Action delete, Action<string, WorldState> loaded)
        {
            var row = UiKit.Box(parent, "menu-row");
            var info = UiKit.Box(row, "menu-world");
            var title = UiKit.Text(info, UiKit.Limit(id, WorldRegistry.MaxWorldNameLength));
            var meta = UiKit.Text(info, "", "menu-meta");
            UiKit.Press(row, "Войти", enter);
            UiKit.Press(row, "Изменить", edit);
            UiKit.Press(row, "Удалить", delete).AddToClassList("menu-delete");
            WorldState valid = null;
            try
            {
                if (!WorldRegistry.IsValidWorldName(id) || !await registry.ExistsAsync(id))
                {
                    UiKit.Set(meta, "Данные недоступны");
                    return;
                }
                var (state, config) = await registry.LoadWorldDataAsync(id);
                string name = UiKit.Limit(config.worldName, WorldRegistry.MaxWorldNameLength);
                UiKit.Set(title, registry.CurrentWorldId.CurrentValue == id ? name + " (текущий)" : name);
                string date = state.lastSaveTime > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(state.lastSaveTime).ToLocalTime().ToString("dd.MM.yyyy HH:mm")
                    : "Новый мир";
                UiKit.Set(meta, state.lineGeneration > 0 ? $"{date}   Поколение {state.lineGeneration}" : date);
                valid = state;
            }
            catch (Exception) { UiKit.Set(meta, "Ошибка загрузки"); }
            finally
            {
                if (row.parent != null) loaded(id, valid);
            }
        }
    }
}
