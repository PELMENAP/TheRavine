using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using System;
using System.Collections.Generic;
using R3;
using TMPro;

using TheRavine.Extensions;
using TheRavine.Generator;

namespace TheRavine.Base
{
    public class Terminal : MonoBehaviour
    {
        // The physical key left of 1: the grave accent in the English layout, "ё" in the Russian one.
        private const string ToggleBinding = "<Keyboard>/backquote";
        private const float ButtonCheckInterval = 0.5f;

        [SerializeField] private TMP_InputField inputField;
        [SerializeField] private TextMeshProUGUI outputWindow;
        [SerializeField] private InputActionReference enterRef;
        [SerializeField] private GameObject terminalObject;
        [SerializeField] private Button confirmButton;
        [SerializeField] private ScriptEditorPresenter scriptEditor;
        [SerializeField] private RiveInputUI inputUI;
        [SerializeField] private RiveEventSettings eventSettings = new();
        private RiveRuntime interpreter;
        private RiveWorldEvents _worldEvents;
        private IDisposable _worldSubscription;

        public CommandManager CommandManager { get; private set; }
        private CommandContext _context;
        private InputBindingAdapter _confirmBinding;
        private InputAction _toggle;
        private GameObject _touchButton;
        private float _nextButtonCheck;
        private RavineLogger logger;
        private ActionMapController actionMapController;
        private readonly CommandHistory _history = new();
        private readonly List<string> _completions = new();

        public void SetActiveTerminal()
        {
            bool newState = !terminalObject.activeSelf;
            terminalObject.SetActive(newState);

            if (newState)
            {
                inputField.Select();
                inputField.ActivateInputField();
                actionMapController.SwitchToPause();
                ControlHintsLauncher.MarkUsed(HintAction.Console);
                UISoundSystem.Instance?.PlayOpen();
            }
            else
            {
                UISoundSystem.Instance?.PlayClose();
                if (!WindowPanel.AnyOpen) actionMapController.SwitchToGameplay();
            }
        }

        // With Shift the key types the "~" of a command; in the script editor or another field it types its letter.
        private void OnToggle(InputAction.CallbackContext context)
        {
            if (_context == null || Keyboard.current.shiftKey.isPressed || IsTypingElsewhere()) return;
            if (!terminalObject.activeSelf && !actionMapController.IsGameplayActive) return;
            SetActiveTerminal();
        }

        private bool IsTypingElsewhere()
        {
            GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            return selected != null && selected.TryGetComponent(out TMP_InputField field) && field != inputField && field.isFocused;
        }

        // The press that opens the console leaves no character in the line.
        private char DropToggleCharacter(string text, int index, char added)
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || keyboard.shiftKey.isPressed) return added;
            return keyboard.backquoteKey.isPressed || keyboard.backquoteKey.wasPressedThisFrame ? '\0' : added;
        }

        private GameObject FindTouchButton()
        {
            foreach (Button button in GetComponentsInChildren<Button>(true))
                for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
                    if (button.onClick.GetPersistentTarget(i) == this && button.onClick.GetPersistentMethodName(i) == nameof(SetActiveTerminal))
                        return button.gameObject;
            return null;
        }

        // A touch player has no key, so only there the button stays on the screen.
        private void RefreshTouchButton()
        {
            if (_touchButton == null || Time.unscaledTime < _nextButtonCheck) return;
            _nextButtonCheck = Time.unscaledTime + ButtonCheckInterval;
            bool wanted = TouchButton.IsTouchControl();
            if (_touchButton.activeSelf != wanted) _touchButton.SetActive(wanted);
        }

        private void OnEnable()
        {
            _confirmBinding = InputBindingAdapter.Bind(confirmButton, enterRef, HandleEnter);

            _toggle = new InputAction("Console", InputActionType.Button, ToggleBinding);
            _toggle.performed += OnToggle;
            _toggle.Enable();

            inputField.onValidateInput = DropToggleCharacter;
            inputField.onSubmit.AddListener(OnInputSubmit);
            inputField.onEndEdit.AddListener(OnInputEndEdit);

            GestureCommandBus.OnGestureCommand += ProcessGesture;
        }

        private void LateUpdate()
        {
            if (_context == null) return;
            RefreshTouchButton();
            if (terminalObject.activeSelf && inputField.isFocused) EditLine(Keyboard.current);
            _worldEvents?.Tick();
            _context.Flush();
        }

        private void EditLine(Keyboard keyboard)
        {
            if (keyboard == null) return;

            if (keyboard.upArrowKey.wasPressedThisFrame)
            {
                if (_history.TryPrevious(out string previous)) SetLine(previous);
            }
            else if (keyboard.downArrowKey.wasPressedThisFrame)
            {
                if (_history.TryNext(out string next)) SetLine(next);
            }
            else if (keyboard.tabKey.wasPressedThisFrame) CompleteLine();
        }

        private void SetLine(string text)
        {
            inputField.text = text;
            inputField.caretPosition = text.Length;
        }

        private void CompleteLine()
        {
            string line = inputField.text;
            if (line.Length == 0 || line[0] != '~' || line.IndexOf(' ') >= 0) return;

            string completed = CommandHistory.Complete(CommandManager.ListNames(), line, _completions);
            if (_completions.Count == 0) return;
            if (_completions.Count > 1 && completed.Length == line.Length) _context.Display(string.Join("  ", _completions));
            SetLine(_completions.Count == 1 ? completed + " " : completed);
        }

        public void Setup(RavineLogger logger, ActionMapController actionMapController)
        {
            this.logger = logger;
            this.actionMapController = actionMapController;
            _touchButton = FindTouchButton();
            terminalObject.SetActive(false);
            SkillGraphLauncher.Ensure();
#if UNITY_EDITOR
            TheRavine.Overlay.F3Overlay.Ensure();
#endif
            BodyReasonsLauncher.Ensure();
            ControlHintsLauncher.Ensure();
            BodyStackLauncher.Ensure();
            ColonyNeedsLauncher.Ensure();
            MarketLauncher.Ensure();
            SlotLauncher.Ensure();
            ColonyBoardLauncher.Ensure();
            EventLogLauncher.Ensure();
            GuideLauncher.Ensure();
            FightButtonsLauncher.Ensure();
            RecoveryLauncher.Ensure();
            ViewLauncher.Ensure();
            ChronicleLauncher.Ensure();
            actionMapController.DisableAll();
            actionMapController.EnableUI();
            actionMapController.SwitchToGameplay();

            interpreter = new RiveRuntime(ExecuteTerminalCommandAsync, logger);
            CommandManager = new CommandManager();

            CommandManager.Register(
                new HelpCommand(),
                new PrintCommand(),
                new ClearCommand(),
                new GraphicsCommand(),
                new RotateCommand(),
                new SkillGraphCommand(),
                new GuideCommand(),
                new CodexCommand(),
                new MarketCommand(),
                new BountyCommand(),
                new LessonCommand(),
                new NewsCommand(),
                new CaravanCommand(),
                new LoanCommand()
            );

#if UNITY_EDITOR || UNITY_ASSERTIONS || UNITY_ENABLE_CHECKS
            if (Debug.isDebugBuild)
            {
                CommandManager.Register(
                    new TeleportCommand(),
                    new SetValueCommand(),
                    new GiveCommand(),
                    new SpawnCommand(),
                    new WeatherCommand(),
                    new IgniteCommand(),
                    new TimeCommand(),
                    new SeasonCommand(),
                    new InfectCommand(),
                    new SeedCommand(),
                    new KillSpeciesCommand(),
                    new ColonyCommand(),
                    new RulesCommand(),
                    new ShowServiceLocatorCommand()
                );
            }
#endif

            _context = new CommandContext(outputWindow, CommandManager, scriptEditor, interpreter);

            if (scriptEditor != null)
            {
                RegisterInteractors();
                RiveWorldSensors.Register(interpreter);
                RiveBodySensors.Register(interpreter);
                _worldEvents = new RiveWorldEvents(interpreter, eventSettings,
                    (name, message) => _context.DisplayPlain($"Обработчик {name}: {message}"));
                scriptEditor.Initialize(_context, interpreter, logger);
                inputUI.Initialize(interpreter, logger);

                scriptEditor.LoadAllFilesToInterpreter().Forget();

                CommandManager.Register(
                    new ExecuteScriptCommand(),
                    new ScheduleScriptCommand(),
                    new StopScriptCommand(),
                    new HandleEventCommand(),
                    new ForgetEventCommand(),
                    new EditorCommand(),
                    new EditFileCommand(),
                    new ScriptInfoCommand(),
                    new DeleteScriptCommand(),
                    new SaveScriptCommand(),
                    new NewScriptCommand(),
                    new CloseScriptCommand()
                );
            }

            ProcessInput("~clear");
            var registry = ServiceLocator.GetService<WorldRegistry>();
            _worldSubscription = registry.CurrentWorldId.Subscribe(_ => interpreter.CancelAll());
        }

        private void RegisterInteractors()
        {
            interpreter.RegisterInteractor(new DigitalLockInteractor(347));
            interpreter.RegisterInteractor(new SequenceValidatorInteractor());
            interpreter.RegisterInteractor(new ChecksumInteractor());
            interpreter.RegisterInteractor(new CollatzInteractor());

            CommandManager.Register(
                new InteractorListCommand(),
                new InteractorResetCommand(),
                new InputCommand()
            );
        }

        private async UniTask<bool> ExecuteTerminalCommandAsync(string command)
        {
            try
            {
                var parts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 0 && parts[0].StartsWith("~"))
                {
                    if (CommandManager.TryGet(parts[0], out var cmd))
                    {
                        if (cmd is IValidatedCommand vc && !vc.Validate(_context))
                            return false;

                        await cmd.ExecuteAsync(parts, _context);
                        return true;
                    }
                    else
                    {
                        _context.DisplayPlain($"Неизвестная команда в скрипте: {parts[0]}");
                        return false;
                    }
                }

                return false;
            }
            catch (Exception ex)
            {
                logger.LogError($"Script terminal command error: {ex}");
                return false;
            }
        }

        public void ReleaseWorld()
        {
            interpreter?.CancelAll();
            if (terminalObject != null) terminalObject.SetActive(false);
        }

        private void HandleEnter() => ProcessCurrentInput();

        private void OnInputSubmit(string value) => ProcessCurrentInput();

        private void OnInputEndEdit(string value)
        {
            if (terminalObject.activeSelf && !string.IsNullOrEmpty(value))
            {
                inputField.Select();
                inputField.ActivateInputField();
            }
        }

        private void ProcessCurrentInput()
        {
            var raw = inputField.text;
            if (string.IsNullOrWhiteSpace(raw)) return;

            var input = raw.TrimEnd('\r', '\n');
            _history.Add(input);
            inputField.text = string.Empty;

            inputField.Select();
            inputField.ActivateInputField();

            ProcessInput(input, true);
        }

        // A gesture named by a number answers a script that waits in "get".
        private void ProcessGesture(string gesture)
        {
            if (int.TryParse(gesture, out int value)) interpreter?.PushInput(value);
            else ProcessInput(gesture, false);
        }

        public async void ProcessInput(string input) => await RunInputAsync(input, false);

        private async void ProcessInput(string input, bool fromUser) => await RunInputAsync(input, fromUser);

        private async UniTask RunInputAsync(string input, bool fromUser)
        {
            if (_context == null) return;

            try
            {
                var parts = input.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 0 && parts[0].StartsWith("~"))
                {
                    if (CommandManager.TryGet(parts[0], out var cmd))
                    {
                        if (cmd is IValidatedCommand vc && !vc.Validate(_context))
                        {
                            if (fromUser) UISoundSystem.Instance?.PlayDeny();
                            return;
                        }

                        if (fromUser) UISoundSystem.Instance?.PlayTerminal();
                        await cmd.ExecuteAsync(parts, _context);
                    }
                    else
                    {
                        if (fromUser) UISoundSystem.Instance?.PlayError();
                        _context.DisplayPlain($"Неизвестная команда: {parts[0]}");
                    }
                }
                else
                {
                    if (fromUser) UISoundSystem.Instance?.PlayTerminal();
                    _context.DisplayPlain(input);
                }
            }
            catch (Exception ex)
            {
                if (fromUser) UISoundSystem.Instance?.PlayError();
                logger.LogError($"Terminal command error: {ex}");
            }
        }

        public void Display(string message) => _context?.Display(message);

        private void OnDestroy()
        {
            _worldSubscription?.Dispose();
            _worldEvents?.Dispose();
            interpreter?.Dispose();
            _context?.Dispose();
        }

        private void OnDisable()
        {
            _confirmBinding?.Unbind();
            if (_toggle != null)
            {
                _toggle.performed -= OnToggle;
                _toggle.Dispose();
            }
            GestureCommandBus.OnGestureCommand -= ProcessGesture;

            if (inputField != null)
            {
                inputField.onValidateInput = null;
                inputField.onSubmit.RemoveListener(OnInputSubmit);
                inputField.onEndEdit.RemoveListener(OnInputEndEdit);
            }
        }
    }
}
