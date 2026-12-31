using System;
using System.Text;
using UnityEngine.UIElements;
using UnityEngine;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;

namespace TheRavine.Base
{
    public partial class ScriptEditorPresenter : MonoBehaviour
    {
        private VisualElement editorPanel;
        private ScrollView files;
        private TextField editorInputField, nameInput;
        public TextField Source => editorInputField;
        private Label numbers, status;
        private Button statusToggle;
        private Action<bool> changed;
        private bool active;
        private int lineCount;

        public void Build(VisualElement parent, Action<bool> onChanged)
        {
            changed = onChanged;
            editorPanel = UiKit.Box(parent, "rive");
            var toolbar = UiKit.Box(editorPanel, "ui-row");
            nameInput = UiKit.Input(toolbar, 128);
            UiKit.PressKey(toolbar, "editor.new", () => CreateNewFile(nameInput.value.Trim()).Forget());
            UiKit.PressKey(toolbar, "editor.save", SaveCurrentFile);
            UiKit.PressKey(toolbar, "editor.run", () => Run().Forget());
            UiKit.PressKey(toolbar, "editor.delete", () =>
            {
                if (currentFileName.Length > 0) DeleteFile(currentFileName).Forget();
            });

            BuildTools(toolbar);
            var body = UiKit.Box(editorPanel, "rive-body");
            files = UiKit.Scroll(body);
            files.AddToClassList("rive-files");
            source = UiKit.Scroll(body, "rive-scroll", ScrollViewMode.VerticalAndHorizontal);
            var code = UiKit.Box(source, "rive-code");
            numbers = UiKit.Text(code, "", "rive-numbers");
            editorInputField = UiKit.Input(code, RiveParser.MaxSourceLength, true);
            editorInputField.AddToClassList("rive-source");
            editorInputField.generateVisualContent += DrawLines;
            editorInputField.RegisterValueChangedCallback(Edited);
            editorPanel.RegisterCallback<KeyDownEvent>(Keys, TrickleDown.TrickleDown);
            editorInputField.RegisterCallback<KeyUpEvent>(_ => Highlight());
            editorInputField.RegisterCallback<PointerUpEvent>(_ => Highlight());
            numbers.enableRichText = true;
            var output = UiKit.Box(editorPanel, "ui-row");
            UiKit.PressKey(output, "ui.output", () => ShowOutput(resultText));
            UiKit.PressKey(output, "ui.errors", () => { ShowOutput(errorText); GoToError(); });
            UiKit.PressKey(output, "ui.help", () => ShowOutput("Ctrl + S · Ctrl + Enter · Ctrl + F · Ctrl + Z / Y · Tab"));
            statusToggle = UiKit.Press(output, "", () => SetStatusVisible(status.style.display.value == DisplayStyle.None));
            status = UiKit.Text(editorPanel, "", "rive-status");
            SetStatusVisible(true);
            Loc.Watch(editorPanel, UpdateStatusToggle);
            SetSource("", 0);
            UiKit.Show(editorPanel, false);
        }

        private void SetStatusVisible(bool visible)
        {
            UiKit.Show(status, visible);
            UpdateStatusToggle();
        }

        private void UpdateStatusToggle()
        {
            if (statusToggle == null || status == null) return;
            bool visible = status.style.display.value != DisplayStyle.None;
            UiKit.Set(statusToggle, Loc.Get(visible ? "editor.status_hide" : "editor.status_show"));
            statusToggle.EnableInClassList("button--selected", visible);
        }

        private void NumberLines(string source)
        {
            int count = 1;
            foreach (char c in source) if (c == '\n') count++;
            if (count == lineCount) return;
            lineCount = count;
            var lines = new StringBuilder();
            for (int i = 1; i < count; i++) lines.Append(i).Append('\n');
            numbers.text = lines.Append(count).ToString();
        }

        private void Report(string message, bool error = true)
        {
            SetStatusVisible(true);
            UiKit.Set(status, message, 512);
            status.EnableInClassList("ui-note", error);
        }

        private async UniTask Run()
        {
            if (currentFileName.Length == 0) { Report(Loc.Get("editor.open")); return; }
            int run = ++runId;
            resultText = errorText = "";
            string file = currentFileName;
            string error = interpreter.LoadFile(file, editorInputField.value);
            if (error != null) { errorText = error; Report(error); GoToError(); return; }
            Report(Loc.Get("editor.running"), false);
            var result = await ExecuteScriptAsync(file);
            if (this == null || file != currentFileName || run != runId) return;
            if (result.Success) resultText = Loc.Format("editor.result", result.ReturnValue);
            else errorText = result.ErrorMessage;
            Report(result.Success ? Loc.Format("editor.result", result.ReturnValue) : result.ErrorMessage, !result.Success);
        }

        private RiveRuntime interpreter;
        private string currentFileName = "";
        private ScriptFileManager scriptFileManager;
        private RavineLogger logger;

        public void Initialize(CommandContext context, RiveRuntime interpreter, RavineLogger logger)
        {
            this.interpreter = interpreter;
            this.logger = logger;
            scriptFileManager = context.scriptFileManager;
        }

        public async UniTaskVoid CreateNewFile(string fileName)
        {
            if (busy || Guard(() => CreateNewFile(fileName).Forget())) return;
            await Perform(() => CreateNewFileCore(fileName));
        }

        private async UniTask CreateNewFileCore(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName) || fileName.Length > 128)
            {
                Report(Loc.Get("editor.length"));
                return;
            }

            if (RiveBuiltInFunctions.IsReserved(fileName))
            {
                Report(Loc.Format("editor.reserved", fileName));
                return;
            }

            bool isExist = await scriptFileManager.ExistsAsync(fileName);

            if (isExist)
            {
                Report(Loc.Format("editor.exists", fileName));
                return;
            }

            Replace(fileName, "", true);
            Report(Loc.Get("editor.created") + fileName, false);
            RefreshFilesList().Forget();

            logger.LogInfo($"Создан новый файл: {fileName}");
        }

        public async UniTaskVoid LoadFile(string fileName)
        {
            if (busy || Guard(() => LoadFile(fileName).Forget())) return;
            await Perform(() => LoadFileCore(fileName));
        }

        private async UniTask LoadFileCore(string fileName)
        {
            if (RiveBuiltInFunctions.IsReserved(fileName))
            {
                Report(Loc.Format("editor.edit", fileName));
                return;
            }

            bool isExist = await scriptFileManager.ExistsAsync(fileName);
            if (!isExist)
            {
                Report(Loc.Format("editor.missing", fileName));
                return;
            }

            var content = await scriptFileManager.LoadAsync(fileName);
            if (content == null || content.Length > RiveParser.MaxSourceLength)
            {
                Report(Loc.Get("editor.unavailable"));
                return;
            }
            Replace(fileName, content, false);
            string error = interpreter.LoadFile(fileName, content);
            Report(error ?? fileName, error != null);
            RefreshFilesList().Forget();

            logger.LogInfo($"Загружен файл: {fileName}");
        }

        public void SaveCurrentFile() => Save().Forget();

        private UniTask Save() => Perform(SaveCore);

        private async UniTask SaveCore()
        {
            if (string.IsNullOrEmpty(currentFileName))
            {
                Report(Loc.Get("editor.no_file"));
                return;
            }

            if (RiveBuiltInFunctions.IsReserved(currentFileName))
            {
                Report(Loc.Format("editor.cannot_save", currentFileName));
                return;
            }

            string content = editorInputField.value;
            string file = currentFileName;
            try
            {
                await scriptFileManager.SaveAsync(file, content);
                if (this == null || file != currentFileName) return;
                Saved(file, content);
                string error = interpreter.LoadFile(file, content);
                RefreshFilesList().Forget();
                Report(error ?? Loc.Get("editor.saved") + file, error != null);
            }
            catch (Exception ex) { Report(ex.Message); }
        }

        public async UniTaskVoid DeleteFile(string fileName)
        {
            if (busy || prompt != null) return;
            Ask(fileName, () => Perform(() => DeleteFileCore(fileName)).Forget());
            await UniTask.CompletedTask;
        }

        private async UniTask DeleteFileCore(string fileName)
        {
            if (RiveBuiltInFunctions.IsReserved(fileName))
            {
                Report(Loc.Format("editor.cannot_delete", fileName));
                return;
            }

            await scriptFileManager.DeleteAsync(fileName);
            interpreter.UnloadFile(fileName);
            interpreter.StopSchedule(fileName);
            if (interpreter.RemoveHandlers(null, fileName) > 0)
                await scriptFileManager.SaveHandlersAsync(interpreter.Handlers);

            if (currentFileName == fileName)
            {
                Replace("", "", false);
            }

            RefreshFilesList().Forget();
            logger.LogInfo($"Удален файл: {fileName}");
        }

        public void ClearEditor()
        {
            if (Guard(ClearEditor)) return;
            Replace("", "", false);
            Report("", false);
        }

        private async UniTaskVoid RefreshFilesList()
        {
            var names = await scriptFileManager.ListIdsAsync();
            if (this == null) return;
            files.Clear();
            foreach (string file in names)
            {
                if (string.IsNullOrEmpty(file)) continue;
                var button = UiKit.Press(files, UiKit.Limit(file, 128), () => LoadFile(file).Forget());
                button.EnableInClassList("button--selected", currentFileName == file);
            }
        }

        public void SetEditorActive(bool visible)
        {
            if (active == visible || editorPanel == null) return;
            if (!visible && CancelPrompt()) return;
            if (!visible && Guard(() => SetEditorActive(false))) return;
            active = visible;
            UiKit.Show(editorPanel, active);
            changed(active);
            if (active)
            {
                RefreshFilesList().Forget();
                AlwaysFocusedInput.Focus(editorInputField);
            }
        }

        public bool IsEditorActive() => active;

        public async UniTask<RiveRuntime.ScriptResult> ExecuteScriptAsync(string fileName, params int[] args)
        {
            if (!interpreter.IsFileLoaded(fileName) && !RiveBuiltInFunctions.IsBuiltIn(fileName))
            {
                var content = await scriptFileManager.LoadAsync(fileName);
                if (content != null)
                {
                    interpreter.LoadFile(fileName, content);
                }
                else
                {
                    return new RiveRuntime.ScriptResult
                    {
                        Success = false,
                        ErrorMessage = Loc.Format("editor.missing", fileName)
                    };
                }
            }

            var values = new object[args.Length];
            for (int i = 0; i < args.Length; i++) values[i] = args[i];
            return await interpreter.ExecuteScriptAsync(fileName, values);
        }

        // Handlers come last: "start" must find its script already loaded.
        public async UniTaskVoid LoadAllFilesToInterpreter()
        {
            await scriptFileManager.InstallSamplesAsync();
            RefreshFilesList().Forget();
            var files = await scriptFileManager.ListIdsAsync();
            foreach (var fileName in files)
            {
                var content = await scriptFileManager.LoadAsync(fileName);
                if (content == null) continue;
                if (RiveBuiltInFunctions.IsReserved(fileName))
                {
                    Report(Loc.Format("editor.rename", fileName));
                    continue;
                }
                interpreter.LoadFile(fileName, content);
            }
            await scriptFileManager.LoadHandlersAsync(interpreter);
        }

        public string GetCurrentFileName() => currentFileName;
        public string GetCurrentContent() => editorInputField.value;
        public void LoadFileToInterpreter(string fileName, string content) => interpreter.LoadFile(fileName, content);
        public void UnloadFileFromInterpreter(string fileName) => interpreter.UnloadFile(fileName);
        public RiveRuntime.ProgramInfo GetFileInfo(string fileName) => interpreter.GetFileInfo(fileName);
        public IReadOnlyCollection<string> GetBuiltInFunctionNames() => interpreter.GetBuiltInFunctionNames();

        public void PushInput(int value) => interpreter.PushInput(value);
        public int GetWaitingInputReaders() => interpreter.GetWaitingInputReaders();
        public void RegisterInteractor(IInteractor interactor) => interpreter.RegisterInteractor(interactor);
        public void UnregisterInteractor(string name) => interpreter.UnregisterInteractor(name);
        public IReadOnlyCollection<string> GetRegisteredInteractors() => interpreter.GetRegisteredInteractors();
        public IInteractor GetInteractor(string name) => interpreter.GetInteractor(name);
    }
}
