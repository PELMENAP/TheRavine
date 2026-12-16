using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Rendering.Universal;
using Cysharp.Threading.Tasks;
using R3;

namespace TheRavine.Base
{
    public enum MenuSection
    {
        Menu,
        Settings,
        Multiplayer,
        Loading
    }
    [Serializable]
    public struct MenuSectionData
    {
        public MenuSection sectionType;
        public GameObject sectionObject;
        public Button[] activationButton;

        public MenuSectionData(MenuSection type, GameObject obj, Button[] btn)
        {
            sectionType = type;
            sectionObject = obj;
            activationButton = btn;
        }
    }

    public class MenuMainScript : MonoBehaviour
    {
        [Header("Menu Sections")]
        [SerializeField] private MenuSectionData[] menuSections;

        [Header("Camera")]
        [SerializeField] private UniversalAdditionalCameraData cameraData;

        [Header("Scene Loading")]
        [SerializeField] private int gameSceneIndex = 2;
        [SerializeField] private int testSceneIndex = 2;

        [Header("Buttons")]
        [SerializeField] private Button quitGameButton;
        [SerializeField] private Button testStartGameButton;

        private readonly ReactiveProperty<MenuSection> currentSection = new(MenuSection.Menu);
        private readonly CompositeDisposable disposables = new();

        private readonly Dictionary<MenuSection, MenuSectionData> sectionLookup = new();

        private SceneLaunchService sceneLaunch;

        private static bool commandLineChecked;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCommandLine() => commandLineChecked = false;

        private void Start()
        {
            // The multiplayer panel can be inactive. Resolve the command once, before menu navigation or the fader.
            if (!commandLineChecked)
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
            InitializeComponents();
            SetupSectionSystem();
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
                // The menu is destroyed by the successful scene switch. Its token only covers world selection.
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

        private void InitializeComponents()
        {
            foreach (var section in menuSections)
                sectionLookup[section.sectionType] = section;

            testStartGameButton?.onClick.AddListener(() =>
            {
                if (sceneLaunch.CanLaunch)
                    sceneLaunch.LaunchTest().Forget();
            });

            quitGameButton.onClick.AddListener(QuitGame);
        }

        private void SetupSectionSystem()
        {
            currentSection
                .Subscribe(OnSectionChanged)
                .AddTo(disposables);

            foreach (var section in menuSections)
            {
                if (section.activationButton == null) continue;

                var type = section.sectionType;

                for(int i = 0; i < section.activationButton.Length; i++)
                {   
                    section.activationButton[i].onClick.AddListener(() =>
                    {
                        if (sceneLaunch.CanLaunch)
                            SwitchToSection(type);
                    });
                }
            }
        }

        private void OnSectionChanged(MenuSection newSection)
        {
            foreach (var section in menuSections)
                section.sectionObject?.SetActive(false);

            if (sectionLookup.TryGetValue(newSection, out var d))
            {
                d.sectionObject?.SetActive(true);
                d.sectionObject?.transform.SetAsLastSibling();
            }
        }

        private void StartInitialization()
        {
            AddCameraToStack(FaderOnTransit.Instance.GetFaderCamera());
            FaderOnTransit.Instance.FadeOut(() =>
            {
                SwitchToSection(MenuSection.Menu);
            });

            SwitchToSection(MenuSection.Menu);
        }

        private void SwitchToSection(MenuSection s)
        {
            if (sceneLaunch.CanLaunch)
                currentSection.Value = s;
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
            disposables.Dispose();
            currentSection.Dispose();
        }
    }

}