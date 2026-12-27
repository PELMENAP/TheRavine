using System;
using UnityEngine;
using UnityEngine.UIElements;
using Cysharp.Threading.Tasks;
using ObservableCollections;
using static UiKit;

namespace TheRavine.Base
{
    public sealed class WorldManagerUI : MonoBehaviour
    {
        private WorldRegistry registry;
        private VisualElement page, controls, listPage, editPage, confirm;
        private Label status, question;
        private TextField nameInput;
        private ScrollView list;
        private string deleting;
        private bool busy;

        public void Build(VisualElement parent, VisualElement navigation)
        {
            registry = ServiceLocator.GetService<WorldRegistry>();
            controls = navigation;
            page = parent;
            listPage = Box(page, "menu-page");
            var creation = Box(listPage, "ui-row");
            Text(creation, "Новый мир");
            nameInput = UiKit.Input(creation, WorldRegistry.MaxWorldNameLength);
            Press(creation, "Создать", () => Run(Create));
            list = Scroll(listPage);
            confirm = Box(page, "menu-page");
            question = UiStyle.Reading(Text(confirm, ""));
            Press(confirm, "Удалить мир", () => Run(Delete));
            Press(confirm, "Отмена", ReturnToList);
            editPage = Box(page, "menu-page");
            status = UiStyle.Reading(Text(page, "", "ui-note"));
            registry.AvailableWorlds.CollectionChanged += Changed;
            ReturnToList();
            Note(registry.LastLoadError);
        }

        private void Changed(in NotifyCollectionChangedEventArgs<string> change) => Refresh();

        private void Refresh()
        {
            list.Clear();
            foreach (string id in registry.AvailableWorlds)
                WorldItemUI.AddRow(list, registry, id, () => Run(() => Load(id, true)),
                    () => Run(() => Load(id, false)), () =>
                    {
                        deleting = id;
                        Set(question, $"Удалить мир «{Limit(id, WorldRegistry.MaxWorldNameLength)}» и его сохранения?");
                        Switch(confirm);
                    });
            if (list.childCount == 0) Text(list, "Сохранённых миров пока нет.");
        }

        private void Switch(VisualElement selected)
        {
            Show(listPage, selected == listPage);
            Show(controls, selected == listPage);
            Show(editPage, selected == editPage);
            Show(confirm, selected == confirm);
            Note("");
        }

        private void ReturnToList()
        {
            Switch(listPage);
            Refresh();
        }

        private void Note(string message) => Set(status, message);

        private async void Run(Func<UniTask> action)
        {
            if (busy) return;
            if (registry.IsLoading.CurrentValue || !ServiceLocator.GetService<SceneLaunchService>().CanLaunch)
            {
                Note("Дождитесь окончания загрузки.");
                return;
            }
            busy = true;
            page.SetEnabled(false);
            controls.SetEnabled(false);
            Note("Загрузка…");
            try { await action(); }
            catch (Exception ex) { Note(ex.Message); }
            finally
            {
                busy = false;
                page.SetEnabled(true);
                controls.SetEnabled(true);
            }
        }

        private async UniTask Create()
        {
            string id = nameInput.value.Trim();
            if (!WorldRegistry.IsValidWorldName(id)) Note("Введите имя мира без служебных символов.");
            else if (registry.AvailableWorlds.Contains(id)) Note("Мир с таким именем уже есть.");
            else if (!await registry.CreateWorldAsync(id)) Note("Не удалось создать мир.");
            else if (this != null)
            {
                nameInput.value = "";
                await Load(id, false);
            }
        }

        private async UniTask Delete()
        {
            if (await registry.DeleteWorldAsync(deleting)) ReturnToList();
            else Note("Не удалось удалить мир.");
        }

        private async UniTask Load(string id, bool launch)
        {
            if (!WorldRegistry.IsValidWorldName(id) || !await registry.LoadWorldAsync(id) || registry.CurrentWorldId.CurrentValue != id)
            {
                Note(string.IsNullOrEmpty(registry.LastLoadError) ? "Не удалось загрузить мир." : registry.LastLoadError);
                return;
            }
            if (this == null) return;
            if (launch)
            {
                if (!await ServiceLocator.GetService<SceneLaunchService>().LaunchGame()) Note("Не удалось войти в мир.");
                return;
            }
            editPage.Clear();
            if (!TryGetComponent(out WorldSettingsUI settings)) settings = gameObject.AddComponent<WorldSettingsUI>();
            settings.Build(Scroll(editPage), Note, Run);
            Press(editPage, "Сохранить и вернуться", () => Run(async () =>
            {
                if (await registry.SaveCurrentWorldAsync() && await registry.UnloadWorldAsync()) ReturnToList();
                else Note("Не удалось сохранить или закрыть мир.");
            }));
            Switch(editPage);
        }

        private void OnDestroy()
        {
            if (registry != null) registry.AvailableWorlds.CollectionChanged -= Changed;
        }
    }
}
