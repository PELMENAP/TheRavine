using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.InputSystem;
using System;
using System.Collections.Generic;

using TheRavine.Extensions;
using TheRavine.EntityControl;

namespace TheRavine.Base
{
    public class Terminal : MonoBehaviour
    {
        // The physical key left of 1: the grave accent in the English layout, "ё" in the Russian one.
        private const string ToggleBinding = "<Keyboard>/backquote";
        private TextField inputField;
        private Label outputWindow;
        private UiLayer layer;
        private VisualElement backdrop, console;
        private ScrollView outputScroll;
        private Button consoleToggle;
        private bool opened;
        private PlayerEntity typing;
        private int toggleFrame = -1;
        private GlobalSettingsController touchSettings;
        private Action<GlobalSettings> _showTouch;
        [SerializeField] private ScriptEditorPresenter scriptEditor;
        [SerializeField] private RiveInputUI inputUI;
        [SerializeField] private RiveEventSettings eventSettings = new();
        private RiveRuntime interpreter;
        private RiveWorldEvents _worldEvents;
        private WorldRegistry _registry;
        private void OnWorldChanged(string _) => interpreter.CancelAll();

        public CommandManager CommandManager { get; private set; }
        private CommandContext _context;
        private InputAction _toggle, escape;
        private RavineLogger logger;
        private ActionMapController actionMapController;
        private readonly CommandHistory _history = new();
        private readonly List<string> _completions = new();

        private void Build()
        {
            layer = new UiLayer("Terminal", 120, transform);
            var touchLayer = UiFocus.GameplayLayer(layer.Root);
            var touch = UiKit.Press(touchLayer, ">_", SetActiveTerminal);
            touch.AddToClassList("terminal-touch");
            touchSettings = ServiceLocator.GetService<GlobalSettingsController>();
            _showTouch = s => UiKit.Show(touch, s.controlType == ControlType.Mobile);
            touchSettings.Settings.Changed += _showTouch;
            _showTouch(touchSettings.Settings.CurrentValue);
            backdrop = UiKit.Box(layer.Root, "window-backdrop");
            console = UiKit.Window(backdrop, "terminal");
            var header = UiKit.Box(console, "ui-row");
            UiKit.TextKey(header, "terminal.title", "section-title");
            UiKit.Box(header, "ui-grow");
            UiKit.Press(header, "Rive", () => scriptEditor.SetEditorActive(!scriptEditor.IsEditorActive()));
            consoleToggle = UiKit.Press(header, "", () => SetConsoleLogVisible(outputScroll == null || outputScroll.style.display.value == DisplayStyle.None));
            UiKit.PressKey(header, "window.close", SetActiveTerminal);
            scriptEditor.Build(console, EditorChanged);
            outputScroll = UiKit.Scroll(console);
            outputScroll.AddToClassList("terminal-log");
            Loc.Watch(header, UpdateConsoleToggle);
            outputWindow = UiKit.Text(outputScroll, "", "terminal-output");
            outputWindow.style.flexShrink = 0;
            outputWindow.style.whiteSpace = WhiteSpace.Normal;
            var row = UiKit.Box(console, "ui-row");
            inputField = UiKit.Input(row, 512);
            AlwaysFocusedInput.Bind(inputField, EditLine);
            UiKit.PressKey(row, "terminal.submit", ProcessCurrentInput);
            inputUI.Build(row);
            escape = new InputAction("Close console", InputActionType.Button, "<Keyboard>/escape", "press(behavior=1)");
            escape.performed += OnEscape;
            UiKit.Show(backdrop, false);
            UiFocus.ConsoleOwner = this;
            UiFocus.Changed += RestoreFocus;
            UiFocus.DismissRequested += Dismiss;
        }

        private void Dismiss()
        {
            if (!opened) return;
            opened = false;
            escape.Disable();
            scriptEditor.SetEditorActive(false);
            UiKit.Show(backdrop, false);
            UiFocus.Set(this, false);
            if (UiFocus.Free)
            {
                actionMapController?.SwitchToGameplay();
                PlayerUiInput.EndTyping(ref typing);
            }
            else typing = null;
        }

        private void RestoreFocus()
        {
            if (!opened) return;
            bool top = UiFocus.Owns(this);
            UiKit.Show(backdrop, top);
            if (top) AlwaysFocusedInput.Focus(scriptEditor.IsEditorActive() ? scriptEditor.Source : inputField);
        }

        private void OnEscape(InputAction.CallbackContext context)
        {
            if (!opened || !UiFocus.ClaimEscape(this, Time.frameCount)) return;
            if (scriptEditor.IsEditorActive()) scriptEditor.SetEditorActive(false);
            else SetActiveTerminal();
        }

        private void SetConsoleLogVisible(bool visible)
        {
            if (outputScroll == null) return;
            UiKit.Show(outputScroll, visible);
            UpdateConsoleToggle();
        }

        private void UpdateConsoleToggle()
        {
            if (consoleToggle == null || outputScroll == null) return;
            bool visible = outputScroll.style.display.value != DisplayStyle.None;
            UiKit.Set(consoleToggle, Loc.Get(visible ? "editor.console_hide" : "editor.console_show"));
            consoleToggle.EnableInClassList("button--selected", visible);
        }

        private void EditorChanged(bool active)
        {
            if (active && !opened) SetActiveTerminal();
            console.EnableInClassList("terminal--editing", active);
            SetConsoleLogVisible(!active);
            if (!active && opened) AlwaysFocusedInput.Focus(inputField);
        }

        public void SetActiveTerminal()
        {
            if (_context == null || !opened && (!UiFocus.Free || !actionMapController.IsGameplayActive)) return;
            if (opened && !UiFocus.Owns(this)) return;
            if (opened && scriptEditor.IsEditorActive())
            {
                scriptEditor.SetEditorActive(false);
                return;
            }
            opened = !opened;
            UiKit.Show(backdrop, opened);
            UiFocus.Set(this, opened);
            if (opened)
            {
                typing = PlayerUiInput.BeginTyping(actionMapController);
                escape.Enable();
                _context.ScrollToTop();
                _context.Flush();
                if (!scriptEditor.IsEditorActive()) AlwaysFocusedInput.Focus(inputField);
                ControlHintsLauncher.MarkUsed(HintAction.Console);
                UISoundSystem.Instance?.PlayOpen();
            }
            else
            {
                escape.Disable();
                scriptEditor.SetEditorActive(false);
                UISoundSystem.Instance?.PlayClose();
                if (!WindowPanel.AnyOpen)
                {
                    actionMapController.SwitchToGameplay();
                    PlayerUiInput.EndTyping(ref typing);
                }
                else typing = null;
            }
        }

        private void OnToggle(InputAction.CallbackContext context)
        {
            if (_context == null || Keyboard.current == null || Keyboard.current.shiftKey.isPressed) return;
            if (opened && layer.Root.focusController.focusedElement is VisualElement focused &&
                !inputField.Contains(focused) && focused.GetFirstAncestorOfType<TextField>() != null) return;
            toggleFrame = Time.frameCount;
            SetActiveTerminal();
        }

        private void OnEnable()
        {
            _toggle = new InputAction("Console", InputActionType.Button, ToggleBinding);
            _toggle.performed += OnToggle;
            _toggle.Enable();
            GestureCommandBus.OnGestureCommand += ProcessGesture;
        }

        private void LateUpdate()
        {
            if (_context == null) return;
            _worldEvents?.Tick();
            if (opened) _context.Flush();
        }

        private void EditLine(KeyDownEvent e)
        {
            if (Time.frameCount == toggleFrame && !e.shiftKey && (e.character is '`' or 'ё' or 'Ё' || e.keyCode == KeyCode.BackQuote))
            {
                e.StopImmediatePropagation();
                return;
            }
            switch (e.keyCode)
            {
                case KeyCode.UpArrow:
                    if (_history.TryPrevious(out string previous)) SetLine(previous);
                    break;
                case KeyCode.DownArrow:
                    if (_history.TryNext(out string next)) SetLine(next);
                    break;
                case KeyCode.Tab: CompleteLine(); break;
                case KeyCode.Return:
                case KeyCode.KeypadEnter: ProcessCurrentInput(); break;
                default: return;
            }
            e.StopImmediatePropagation();
            inputField.focusController?.IgnoreEvent(e);
        }

        private void SetLine(string text)
        {
            inputField.value = text;
            inputField.SelectRange(text.Length, text.Length);
        }

        private void CompleteLine()
        {
            string line = inputField.value;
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
            if (scriptEditor == null) scriptEditor = gameObject.AddComponent<ScriptEditorPresenter>();
            if (inputUI == null) inputUI = gameObject.AddComponent<RiveInputUI>();
            Build();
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
                    (name, message) => _context.DisplayPlain($"Handler {name}: {message}"));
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
            _registry = registry;
            registry.CurrentWorldId.Changed += OnWorldChanged;
            OnWorldChanged(registry.CurrentWorldId.CurrentValue);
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
                        _context.DisplayPlain($"Unknown command in script: {parts[0]}");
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
            typing = null;
            escape.Disable();
            opened = false;
            UiFocus.Set(this, false);
            scriptEditor.SetEditorActive(false);
            UiKit.Show(backdrop, false);
        }

        private void ProcessCurrentInput()
        {
            var raw = inputField.value;
            if (string.IsNullOrWhiteSpace(raw)) return;

            var input = raw.TrimEnd('\r', '\n');
            _history.Add(input);
            inputField.value = string.Empty;

            AlwaysFocusedInput.Focus(inputField);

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

            if (fromUser) _context.BeginReply();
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
                        _context.DisplayPlain($"Unknown command: {parts[0]}");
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
            if (_registry != null) _registry.CurrentWorldId.Changed -= OnWorldChanged;
            _worldEvents?.Dispose();
            interpreter?.Dispose();
            _context?.Dispose();
            if (escape != null)
            {
                escape.performed -= OnEscape;
                escape.Dispose();
            }
            if (touchSettings != null) touchSettings.Settings.Changed -= _showTouch;
            UiFocus.Changed -= RestoreFocus;
            UiFocus.DismissRequested -= Dismiss;
            if (UiFocus.Owns(this) || ReferenceEquals(UiFocus.ConsoleOwner, this)) UiFocus.ConsoleOwner = null;
            UiFocus.Set(this, false);
            layer?.Dispose();
        }

        private void OnDisable()
        {
            if (_toggle != null)
            {
                _toggle.performed -= OnToggle;
                _toggle.Dispose();
            }
            GestureCommandBus.OnGestureCommand -= ProcessGesture;
        }
    }
}
