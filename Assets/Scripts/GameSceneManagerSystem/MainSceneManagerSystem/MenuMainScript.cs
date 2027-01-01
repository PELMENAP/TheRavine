using System;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.Rendering.Universal;
using Cysharp.Threading.Tasks;

namespace TheRavine.Base
{
    public class MenuMainScript : MonoBehaviour
    {
        [Header("Camera")]
        [SerializeField] private UniversalAdditionalCameraData cameraData;

        [Header("Scene Loading")]
        [SerializeField] private int gameSceneIndex = 1;

        [Header("Entrance")]
        [SerializeField] private Sprite titleLogo;

        private UiLayer layer;
        private NetworkUIController controller;
        private SceneLaunchService sceneLaunch;

        private static bool commandLineChecked;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCommandLine() => commandLineChecked = false;

        private void Start() => StartMenuAsync().Forget();

        private async UniTaskVoid StartMenuAsync()
        {
            bool firstVisit = !commandLineChecked;
            if (firstVisit)
            {
                commandLineChecked = true;
                Debug.Log($"TheRavine {Application.version} build {Application.buildGUID} Unity {Application.unityVersion} {Application.platform} development={Debug.isDebugBuild}");
                var request = DedicatedLaunchArgs.Read(Environment.GetCommandLineArgs(), out string world, out string error);
                if (request != DedicatedLaunchRequest.None)
                {
                    if (request == DedicatedLaunchRequest.Invalid) ReportServerFailure(error);
                    else LaunchServerAsync(world, gameSceneIndex, destroyCancellationToken).Forget();
                    return;
                }
            }
            if (!GraphicsDeviceAvailability.HasDevice) return;
            await SceneLoader.WhenIdle;
            if (this == null) return;
            TheRavine.ViewControl.ViewOrientation.Set(0f, 0f);
            InitializeSceneLauncher();
            if (!await ServiceLocator.GetService<GlobalSettingsController>().WhenReady() || this == null) return;
            BuildMenu(firstVisit);
            StartInitialization();
        }

        private static async UniTask LaunchServerAsync(string world, int sceneIndex, System.Threading.CancellationToken token)
        {
            try
            {
                var registry = ServiceLocator.GetService<WorldRegistry>();
                await UniTask.WaitUntil(() => !registry.IsLoading.CurrentValue, cancellationToken: token);
                if (!registry.AvailableWorlds.Contains(world) || !await registry.LoadWorldAsync(world) ||
                    registry.CurrentWorldId.CurrentValue != world)
                {
                    ReportServerFailure($"Dedicated server could not load world '{world}'.");
                    return;
                }
                token.ThrowIfCancellationRequested();
                var connection = new NetworkConnectionManager(sceneIndex);
                if (!await connection.StartServerAsync()) ReportServerFailure($"Failed to start server for '{world}'.");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) { ReportServerFailure(ex.Message); }
        }

        private static void ReportServerFailure(string message)
        {
            Debug.LogError(message);
            if (Application.isBatchMode) Application.Quit(1);
        }

        private void InitializeSceneLauncher()
        {
            sceneLaunch = new SceneLaunchService(
                gameSceneIndex,
                NetworkConnectionManager.LaunchLocalAsync,
                cameraData,
                FaderOnTransit.Instance.GetFaderCamera()
            );

            ServiceLocator.Register(sceneLaunch);
        }

        private void BuildMenu(bool firstVisit)
        {
            layer = new UiLayer("Menu", 80);
            var entranceLayer = UiKit.Box(layer.Root, "menu-entrance-layer");
            entranceLayer.pickingMode = PickingMode.Ignore;
            UiKit.Emblem(entranceLayer, "menu-ribbon", SlavicMotifs.DrawGrowth).AddToClassList("menu-ribbon--left");
            UiKit.Emblem(entranceLayer, "menu-ribbon", SlavicMotifs.DrawGrowth).AddToClassList("menu-ribbon--right");
            var entrance = UiKit.Box(entranceLayer, "menu-entrance");
            var crest = UiKit.Box(entrance, "menu-crest");
            if (titleLogo != null)
                UiKit.Add(crest, new Image { sprite = titleLogo, scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore }, "menu-logo");
            else UiKit.Emblem(crest, "menu-logo", RavineMark.Draw);
            UiKit.Text(crest, "THE RAVINE", "menu-entrance-title");
            var entranceActions = UiKit.Box(entrance, "menu-entrance-actions");
            var backdrop = UiKit.Box(layer.Root, "window-backdrop");
            var menu = UiKit.Window(backdrop, "menu");
            void ShowEntrance(bool visible)
            {
                UiKit.Show(entranceLayer, visible);
                UiKit.Show(backdrop, !visible);
            }

            void Enter(bool showMenu)
            {
                if (sceneLaunch.CanLaunch) ShowEntrance(!showMenu);
            }

            ShowEntrance(firstVisit);
            UiKit.Text(menu, $"THE RAVINE  {Application.version}", "menu-title");
            var nav = UiKit.Box(menu, "ui-row");
            var worlds = UiKit.Box(menu, "menu-page");
            var settings = UiKit.Box(menu, "menu-page");
            var network = UiKit.Box(menu, "menu-page");

            Button worldsTab = null, settingsTab = null, networkTab = null;
            worldsTab = UiKit.PressKey(nav, "menu.worlds", () => Select(worlds));
            settingsTab = UiKit.PressKey(nav, "menu.settings", () => Select(settings));
            networkTab = UiKit.PressKey(nav, "menu.network", () => Select(network));

            void Select(VisualElement page)
            {
                if (!sceneLaunch.CanLaunch) return;
                worldsTab.EnableInClassList("button--selected", page == worlds);
                settingsTab.EnableInClassList("button--selected", page == settings);
                networkTab.EnableInClassList("button--selected", page == network);
                UiKit.Show(worlds, page == worlds);
                UiKit.Show(settings, page == settings);
                UiKit.Show(network, page == network);
            }
            UiKit.Box(nav, "ui-grow");
            UiKit.PressKey(nav, "menu.back", () => Enter(false));
            void ShowWorlds()
            {
                Select(worlds);
                ShowEntrance(false);
            }
            if (!TryGetComponent(out WorldManagerUI worldManager)) worldManager = gameObject.AddComponent<WorldManagerUI>();
            var resume = UiKit.Press(entranceActions, "", () =>
            {
                if (sceneLaunch.CanLaunch) worldManager.Continue(ShowWorlds);
            });
            UiKit.MarkAction(resume);
            resume.AddToClassList("menu-resume");
            var resumeStack = UiKit.Box(resume, "menu-resume__stack");
            resumeStack.pickingMode = PickingMode.Ignore;
            UiKit.TextKey(resumeStack, "menu.continue", "menu-resume__action");
            UiKit.Text(resumeStack, "", "menu-resume__world");
            var play = UiKit.Press(entranceActions, Loc.Get("menu.play"), () => Enter(true));
            UiKit.MarkAction(play);
            UiKit.PressKey(entranceLayer, "menu.quit", QuitGame).AddToClassList("menu-exit");
            worldManager.Build(worlds, nav, entranceLayer, resume, play);
            var settingsUi = GetComponentInChildren<SettingsUI>(true);
            if (settingsUi == null) settingsUi = gameObject.AddComponent<SettingsUI>();
            settingsUi.Build(settings);
            controller = GetComponentInChildren<NetworkUIController>(true);
            if (controller == null) controller = FindAnyObjectByType<NetworkUIController>(FindObjectsInactive.Include);
            if (controller != null) controller.Build(network, nav, gameSceneIndex);
            else UiKit.TextKey(network, "menu.network_unavailable");
            Select(worlds);
        }

        private void StartInitialization()
        {
            AddCameraToStack(FaderOnTransit.Instance.GetFaderCamera());
            FaderOnTransit.Instance.FadeOut(null);
        }

        private void AddCameraToStack(Camera cam)
        {
            if (cam != null && cameraData != null && !cameraData.cameraStack.Contains(cam))
                cameraData.cameraStack.Add(cam);
        }

        private void QuitGame()
        {
            if (!sceneLaunch.CanLaunch) return;

    #if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
    #else
            Application.Quit();
    #endif
        }

        private void OnDestroy()
        {
            ServiceLocator.Services.Unregister(sceneLaunch);
            if (controller != null) controller.Release();
            layer?.Dispose();
        }
    }

}
