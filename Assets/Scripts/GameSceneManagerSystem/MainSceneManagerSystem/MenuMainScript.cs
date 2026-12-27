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
        [SerializeField] private int gameSceneIndex = 2;
        [SerializeField] private int testSceneIndex = 2;

        [Header("Entrance")]
        [SerializeField, Min(1f)] private float sealTurnSeconds = 180f;

        private UiLayer layer;
        private IVisualElementScheduledItem sealMotion;
        private NetworkUIController controller;
        private SceneLaunchService sceneLaunch;

        private static bool commandLineChecked;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCommandLine() => commandLineChecked = false;

        private void Start()
        {
            bool firstVisit = !commandLineChecked;
            if (firstVisit)
            {
                commandLineChecked = true;
                var request = DedicatedLaunchArgs.Read(Environment.GetCommandLineArgs(), out string world, out string error);
                if (request != DedicatedLaunchRequest.None)
                {
                    if (request == DedicatedLaunchRequest.Invalid) ReportServerFailure(error);
                    else LaunchServerAsync(world, gameSceneIndex, destroyCancellationToken).Forget();
                    return;
                }
            }
            if (!GraphicsDeviceAvailability.HasDevice) return;
            InitializeSceneLauncher();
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
                testSceneIndex,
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
            UiKit.Band(entranceLayer, "menu-ribbon", false, 2).AddToClassList("menu-ribbon--left");
            UiKit.Band(entranceLayer, "menu-ribbon", false, 2).AddToClassList("menu-ribbon--right");
            var entrance = UiKit.Box(entranceLayer, "menu-entrance");
            float angle = 0f;
            var seal = UiKit.Emblem(entrance, "menu-entrance-seal", ctx =>
                SlavicMotifs.DrawOberegSeal(ctx, ctx.visualElement.contentRect,
                    SlavicMotifs.Palette.Bone, SlavicMotifs.Palette.CurrentAccent(), angle));
            void Rotate()
            {
                float phase = WorldDayPhase.Sun != null || WorldDayPhase.Rate > 0f
                    ? WorldDayPhase.Value
                    : (float)(Time.unscaledTimeAsDouble % sealTurnSeconds / sealTurnSeconds);
                float next = phase * (2f * Mathf.PI);
                if (Mathf.Approximately(angle, next)) return;
                angle = next;
                seal.MarkDirtyRepaint();
            }
            sealMotion = seal.schedule.Execute(Rotate).Every(250);
            UiKit.Text(entrance, "THE RAVINE", "menu-entrance-title");
            var entranceActions = UiKit.Box(entrance, "menu-entrance-actions");
            var backdrop = UiKit.Box(layer.Root, "window-backdrop");
            var menu = UiKit.Window(backdrop, "menu");
            void ShowEntrance(bool visible)
            {
                UiKit.Show(entranceLayer, visible);
                UiKit.Show(backdrop, !visible);
                if (visible) sealMotion.Resume();
                else sealMotion.Pause();
            }

            void Enter(bool showMenu)
            {
                if (sceneLaunch.CanLaunch) ShowEntrance(!showMenu);
            }

            ShowEntrance(firstVisit);
            UiKit.Text(menu, "THE RAVINE", "menu-title");
            var nav = UiKit.Box(menu, "ui-row");
            var worlds = UiKit.Box(menu, "menu-page");
            var settings = UiKit.Box(menu, "menu-page");
            var network = UiKit.Box(menu, "menu-page");

            void Select(VisualElement page)
            {
                if (!sceneLaunch.CanLaunch) return;
                UiKit.Show(worlds, page == worlds);
                UiKit.Show(settings, page == settings);
                UiKit.Show(network, page == network);
            }
            UiKit.Press(nav, "Миры", () => Select(worlds));
            UiKit.Press(nav, "Настройки", () => Select(settings));
            UiKit.Press(nav, "Сеть", () => Select(network));
            if (Debug.isDebugBuild)
            {
                UiKit.Press(nav, "Тест", () =>
                {
                    if (sceneLaunch.CanLaunch) sceneLaunch.LaunchTest().Forget();
                });
            }
            UiKit.Box(nav, "ui-grow");
            UiKit.Press(nav, "Назад", () => Enter(false));
            void ShowWorlds()
            {
                Select(worlds);
                ShowEntrance(false);
            }
            if (!TryGetComponent(out WorldManagerUI worldManager)) worldManager = gameObject.AddComponent<WorldManagerUI>();
            var resume = UiKit.Press(entranceActions, "Продолжить", () =>
            {
                if (sceneLaunch.CanLaunch) worldManager.Continue(ShowWorlds);
            });
            UiKit.Show(resume, false);
            UiKit.Press(entranceActions, "Играть", () => Enter(true));
            UiKit.Press(entranceActions, "Выйти", QuitGame);
            worldManager.Build(worlds, nav, resume);
            var settingsUi = GetComponentInChildren<SettingsUI>(true);
            if (settingsUi == null) settingsUi = gameObject.AddComponent<SettingsUI>();
            settingsUi.Build(settings);
            controller = GetComponentInChildren<NetworkUIController>(true);
            if (controller == null) controller = FindAnyObjectByType<NetworkUIController>(FindObjectsInactive.Include);
            if (controller != null) controller.Build(network, nav);
            else UiKit.Text(network, "Сеть недоступна");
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
            sealMotion?.Pause();
            layer?.Dispose();
        }
    }

}
