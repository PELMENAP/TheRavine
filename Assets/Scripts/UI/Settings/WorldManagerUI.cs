using System;
using UnityEngine;
using UnityEngine.UIElements;
using Cysharp.Threading.Tasks;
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
        private Button resume, play, selectedRow;
        private VisualElement detail, createPage;
        private string selection, resumeIdentity, deletingIdentity;
        private int revision;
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
            PressKey(listPage, "worlds.new_world", () => { Switch(createPage); nameInput.Focus(); });
            createPage = Box(page, "menu-page");
            var creation = Box(createPage, "ui-row");
            TextKey(creation, "worlds.new_world");
            nameInput = UiKit.Input(creation, WorldRegistry.MaxWorldNameLength);
            PressKey(creation, "menu.create", () => Run(Create));
            PressKey(createPage, "menu.cancel", ReturnToList);
            var browser = Box(listPage, "menu-page");
            browser.RegisterCallback<GeometryChangedEvent>(e =>
                browser.style.flexDirection = e.newRect.width < 580 ? FlexDirection.Column : FlexDirection.Row);
            list = Scroll(browser);
            list.style.flexBasis = 0;
            detail = Scroll(browser);
            detail.style.flexBasis = 0;
            detail.style.flexGrow = 2;
            detail.style.paddingLeft = 12;
            page.RegisterCallback<KeyDownEvent>(e =>
            {
                if (busy || e.keyCode != KeyCode.Escape || listPage.style.display.value != DisplayStyle.None ||
                    editPage.style.display.value != DisplayStyle.None) return;
                e.StopPropagation();
                ReturnToList();
            });
            confirm = Box(page, "menu-page");
            question = UiStyle.Reading(Text(confirm, ""));
            PressKey(confirm, "menu.cancel", ReturnToList);
            PressKey(confirm, "worlds.delete_world", () => Run(Delete)).AddToClassList("menu-delete");
            editPage = Box(page, "menu-page");
            status = UiStyle.Reading(Text(page, "", "ui-note"));
            registry.AvailableWorldsChanged += Refresh;
            Loc.Watch(page, () =>
            {
                Refresh();
                if (deleting != null) Set(question, Loc.Format("worlds.delete_world_and_its_saves", Limit(deleting, WorldRegistry.MaxWorldNameLength)));
                Note("");
            });
            Switch(listPage);
            Note(registry.LastLoadError);
        }

        private void Refresh()
        {
            if (selection != null && !registry.AvailableWorlds.Contains(selection)) selection = null;
            int version = ++revision;
            selectedRow = null;
            detail.Clear();
            resumeIdentity = resumeId = null;
            newestSave = 0;
            ShowResume(false);
            list.Clear();
            pendingRows = registry.AvailableWorlds.Count;
            foreach (string id in registry.AvailableWorlds)
            {
                var row = Add(list, new Button { text = Limit(id, WorldRegistry.MaxWorldNameLength), enableRichText = false }, "button");
                row.AddToClassList("world-choice");
                row.SetEnabled(false);
                WorldItemUI.Read(registry, id, (state, meta) =>
                {
                    if (this == null || revision != version) return;
                    ConsiderResume(id, state);
                    row.SetEnabled(true);
                    void Select()
                    {
                        selectedRow?.RemoveFromClassList("button--selected");
                        selectedRow = row;
                        selection = id;
                        row.AddToClassList("button--selected");
                        detail.Clear();
                        UiStyle.Reading(Text(detail, id));
                        UiStyle.Reading(Text(detail, meta));
                        if (state != null)
                        {
                            var enter = PressKey(detail, "worlds.enter", () => Run(() => Launch(id, state.worldIdentity)));
                            MarkAction(enter);
                            PressKey(detail, "worlds.edit", () => Run(() => Edit(id)));
                        }
                        PressKey(detail, "worlds.delete", () =>
                        {
                            deleting = id;
                            deletingIdentity = state?.worldIdentity;
                            Set(question, Loc.Format("worlds.delete_world_and_its_saves", id));
                            Switch(confirm);
                            confirm.Q<Button>().Focus();
                        }).AddToClassList("menu-delete");
                    }
                    row.clicked += Select;
                    if (selection == id || selection == null && (resumeId == id || selectedRow == null && state != null))
                    {
                        string previous = selection;
                        Select();
                        selection = previous;
                    }
                });
            }
            if (list.childCount == 0) TextKey(list, "worlds.no_saved_worlds_yet");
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
                resumeIdentity = state.worldIdentity;
            }
            if (--pendingRows == 0) ShowResume(resumeId != null);
        }

        private void ShowResume(bool available)
        {
            Show(resume, available);
            if (available) Set(resume, Loc.Get("worlds.continue_n") + Limit(resumeId, WorldRegistry.MaxWorldNameLength));
            Set(play, available ? Loc.Get("worlds.menu") : Loc.Get("menu.play"));
            play.EnableInClassList("button--primary", !available);
        }

        public void Continue(Action showWorlds)
        {
            if (resumeId == null || !sceneLaunch.CanLaunch) return;
            Run(() => Launch(resumeId, resumeIdentity, showWorlds));
        }

        private void Switch(VisualElement selected)
        {
            Show(createPage, selected == createPage);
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
                Note(Loc.Get("worlds.wait_for_loading_to_finish"));
                return;
            }
            busy = true;
            page.SetEnabled(false);
            controls.SetEnabled(false);
            Note(Loc.Get("worlds.loading"));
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
            if (!WorldRegistry.IsValidWorldName(id)) Note(Loc.Get("worlds.enter_a_world_name_without_reserved"));
            else if (registry.AvailableWorlds.Contains(id)) Note(Loc.Get("worlds.world_name_already_taken"));
            else if (!await registry.CreateWorldAsync(id)) Note(Loc.Get("worlds.could_not_create_world"));
            else if (this != null)
            {
                nameInput.value = "";
                await Edit(id);
            }
        }

        private async UniTask Delete()
        {
            if (deleting == null) return;
            if (!string.IsNullOrEmpty(deletingIdentity))
            {
                var (state, _) = await registry.LoadWorldDataAsync(deleting);
                if (state?.worldIdentity != deletingIdentity)
                {
                    ReturnToList();
                    Note(Loc.Get("worlds.save_changed_select_world_again"));
                    return;
                }
            }
            bool wasLast = deleting == resumeId;
            if (!await registry.DeleteWorldAsync(deleting)) { Note(Loc.Get("worlds.could_not_delete_world")); return; }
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
                Note(string.IsNullOrEmpty(registry.LastLoadError) ? Loc.Get("worlds.could_not_load_world") : registry.LastLoadError);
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
                    Note(Loc.Get("worlds.save_changed_select_world_again"));
                    return;
                }
                launched = sceneLaunch.CanLaunch && await sceneLaunch.LaunchGame();
                if (!launched) { Note(Loc.Get("worlds.could_not_enter_world")); return; }
                PlayerPrefs.SetString(LastPlayed, identity);
                PlayerPrefs.Save();
            }
            finally
            {
                entrance.SetEnabled(true);
                if (!launched && this != null)
                {
                    if (registry.HasLoadedWorld && registry.CurrentWorldId.CurrentValue == id)
                        await registry.UnloadWorldAsync();
                    failed?.Invoke();
                }
            }
        }

        private async UniTask Edit(string id)
        {
            if (!await Load(id)) return;
            editPage.Clear();
            if (!TryGetComponent(out WorldSettingsUI settings)) settings = gameObject.AddComponent<WorldSettingsUI>();
            settings.Build(Scroll(editPage), Note, Run);
            var footer = Box(editPage, "menu-footer");
            var save = PressKey(footer, "worlds.save_and_return", () => Run(async () =>
            {
                if (await registry.SaveCurrentWorldAsync() && await registry.UnloadWorldAsync()) ReturnToList();
                else Note(Loc.Get("worlds.could_not_save_or_close_world"));
            }));
            MarkAction(save);
            Switch(editPage);
        }

        private void OnDestroy()
        {
            if (registry != null) registry.AvailableWorldsChanged -= Refresh;
        }
    }
}
