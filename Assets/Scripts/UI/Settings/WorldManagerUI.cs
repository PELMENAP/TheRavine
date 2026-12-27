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
        private const string LastPlayed = "ravine.lastPlayedWorld";
        private WorldRegistry registry;
        private VisualElement entrance, page, controls, listPage, editPage, confirm;
        private Label status, question;
        private TextField nameInput;
        private ScrollView list;
        private Button resume, play;
        private SceneLaunchService sceneLaunch;
        private int pendingRows;
        private string deleting, lastIdentity, resumeId;
        private long newestSave;
        private bool busy;

        public void Build(VisualElement parent, VisualElement navigation, VisualElement entranceLayer, Button continueButton, Button playButton)
        {
            registry = ServiceLocator.GetService<WorldRegistry>();
            sceneLaunch = ServiceLocator.GetService<SceneLaunchService>();
            controls = navigation;
            entrance = entranceLayer;
            resume = continueButton;
            play = playButton;
            lastIdentity = PlayerPrefs.GetString(LastPlayed);
            page = parent;
            listPage = Box(page, "menu-page");
            var creation = Box(listPage, "ui-row");
            Text(creation, "Новый мир");
            nameInput = UiKit.Input(creation, WorldRegistry.MaxWorldNameLength);
            Press(creation, "Создать", () => Run(Create));
            list = Scroll(listPage);
            confirm = Box(page, "menu-page");
            question = UiStyle.Reading(Text(confirm, ""));
            Press(confirm, "Отмена", ReturnToList);
            Press(confirm, "Удалить мир", () => Run(Delete)).AddToClassList("menu-delete");
            editPage = Box(page, "menu-page");
            status = UiStyle.Reading(Text(page, "", "ui-note"));
            registry.AvailableWorlds.CollectionChanged += Changed;
            ReturnToList();
            Note(registry.LastLoadError);
        }

        private void Changed(in NotifyCollectionChangedEventArgs<string> change) => Refresh();

        private void Refresh()
        {
            resumeId = null;
            newestSave = 0;
            ShowResume(false);
            list.Clear();
            pendingRows = registry.AvailableWorlds.Count;
            foreach (string id in registry.AvailableWorlds)
                WorldItemUI.AddRow(list, registry, id, () => Run(() => Launch(id)),
                    () => Run(() => Edit(id)), () =>
                    {
                        deleting = id;
                        Set(question, $"Удалить мир «{Limit(id, WorldRegistry.MaxWorldNameLength)}» и его сохранения?");
                        Switch(confirm);
                    }, ConsiderResume);
            if (list.childCount == 0) Text(list, "Сохранённых миров пока нет");
        }

        // Older installs have no last-played key. Only saves with a player qualify.
        public static bool IsResumeCandidate(WorldState state, string identity, long newestSave)
        {
            if (state == null) return false;
            if (state.worldIdentity != null && (!Guid.TryParseExact(state.worldIdentity, "N", out var guid) || guid == Guid.Empty))
                return false;
            return !string.IsNullOrEmpty(identity) ? state.worldIdentity == identity
                : state.lineGeneration > 0 && state.lastSaveTime > newestSave;
        }

        private void ConsiderResume(string id, WorldState state)
        {
            if (this == null) return;
            if (IsResumeCandidate(state, lastIdentity, newestSave))
            {
                newestSave = state.lastSaveTime;
                resumeId = id;
            }
            if (--pendingRows == 0) ShowResume(resumeId != null);
        }

        private void ShowResume(bool available)
        {
            Show(resume, available);
            if (available) Set(resume, "Продолжить\n" + Limit(resumeId, WorldRegistry.MaxWorldNameLength));
            Set(play, available ? "Меню" : "Играть");
            play.EnableInClassList("button--primary", !available);
        }

        public void Continue(Action showWorlds)
        {
            if (resumeId == null || !sceneLaunch.CanLaunch) return;
            Run(() => Launch(resumeId, lastIdentity, showWorlds));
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
            deleting = null;
            Switch(listPage);
            Refresh();
        }

        private void Note(string message) => Set(status, message);

        private async void Run(Func<UniTask> action)
        {
            if (busy) return;
            if (registry.IsLoading.CurrentValue || !sceneLaunch.CanLaunch)
            {
                Note("Дождитесь окончания загрузки");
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
            if (!WorldRegistry.IsValidWorldName(id)) Note("Введите имя мира без служебных символов");
            else if (registry.AvailableWorlds.Contains(id)) Note("Мир с таким именем уже есть");
            else if (!await registry.CreateWorldAsync(id)) Note("Не удалось создать мир");
            else if (this != null)
            {
                nameInput.value = "";
                await Edit(id);
            }
        }

        private async UniTask Delete()
        {
            if (deleting == null) return;
            bool wasLast = deleting == resumeId;
            if (!await registry.DeleteWorldAsync(deleting)) { Note("Не удалось удалить мир"); return; }
            if (wasLast)
            {
                lastIdentity = "";
                PlayerPrefs.DeleteKey(LastPlayed);
                PlayerPrefs.Save();
            }
            ReturnToList();
        }

        private async UniTask<bool> Load(string id)
        {
            if (!WorldRegistry.IsValidWorldName(id) || !await registry.LoadWorldAsync(id) || registry.CurrentWorldId.CurrentValue != id)
            {
                Note(string.IsNullOrEmpty(registry.LastLoadError) ? "Не удалось загрузить мир" : registry.LastLoadError);
                return false;
            }
            return this != null;
        }

        private async UniTask Launch(string id, string expectedIdentity = null, Action failed = null)
        {
            bool launched = false;
            entrance.SetEnabled(false);
            try
            {
                if (!sceneLaunch.CanLaunch || !await Load(id))
                {
                    if (id == resumeId) ShowResume(false);
                    return;
                }
                string identity = registry.GetCurrentState().worldIdentity;
                if (!string.IsNullOrEmpty(expectedIdentity) && expectedIdentity != identity)
                {
                    ShowResume(false);
                    Note("Сохранение изменилось, выберите мир заново");
                    return;
                }
                launched = sceneLaunch.CanLaunch && await sceneLaunch.LaunchGame();
                if (!launched) { Note("Не удалось войти в мир"); return; }
                PlayerPrefs.SetString(LastPlayed, identity);
                PlayerPrefs.Save();
            }
            finally
            {
                entrance.SetEnabled(true);
                if (!launched && this != null) failed?.Invoke();
            }
        }

        private async UniTask Edit(string id)
        {
            if (!await Load(id)) return;
            editPage.Clear();
            if (!TryGetComponent(out WorldSettingsUI settings)) settings = gameObject.AddComponent<WorldSettingsUI>();
            settings.Build(Scroll(editPage), Note, Run);
            var footer = Box(editPage, "menu-footer");
            var save = Press(footer, "Сохранить и вернуться", () => Run(async () =>
            {
                if (await registry.SaveCurrentWorldAsync() && await registry.UnloadWorldAsync()) ReturnToList();
                else Note("Не удалось сохранить или закрыть мир");
            }));
            MarkAction(save);
            Switch(editPage);
        }

        private void OnDestroy()
        {
            if (registry != null) registry.AvailableWorlds.CollectionChanged -= Changed;
        }
    }
}
