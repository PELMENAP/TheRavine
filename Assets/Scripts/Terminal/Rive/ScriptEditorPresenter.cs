using System;
using System.Text;
using UnityEngine.UIElements;
using UnityEngine;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;

namespace TheRavine.Base
{
    public class ScriptEditorPresenter : MonoBehaviour
    {
        private VisualElement editorPanel;
        private ScrollView files;
        private TextField editorInputField, nameInput;
        private Label numbers, status;
        private Action<bool> changed;
        private bool active;
        private int lineCount;

        public void Build(VisualElement parent, Action<bool> onChanged)
        {
            changed = onChanged;
            editorPanel = UiKit.Box(parent, "rive");
            var toolbar = UiKit.Box(editorPanel, "ui-row");
            nameInput = UiKit.Input(toolbar, 128);
            UiKit.Press(toolbar, "Новый", () => CreateNewFile(nameInput.value.Trim()).Forget());
            UiKit.Press(toolbar, "Сохранить", SaveCurrentFile);
            UiKit.Press(toolbar, "Запуск", () => Run().Forget());
            UiKit.Press(toolbar, "Удалить", () =>
            {
                if (currentFileName.Length > 0) DeleteFile(currentFileName).Forget();
            });

            var body = UiKit.Box(editorPanel, "rive-body");
            files = UiKit.Scroll(body);
            files.AddToClassList("rive-files");
            var source = UiKit.Add(body, new ScrollView(ScrollViewMode.VerticalAndHorizontal), "rive-scroll");
            source.verticalScrollerVisibility = source.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            var code = UiKit.Box(source, "rive-code");
            numbers = UiKit.Text(code, "", "rive-numbers");
            editorInputField = UiKit.Input(code, RiveParser.MaxSourceLength, true);
            editorInputField.AddToClassList("rive-source");
            editorInputField.RegisterValueChangedCallback(e => NumberLines(e.newValue));
            status = UiKit.Text(editorPanel, "", "rive-status");
            NumberLines("");
            UiKit.Show(editorPanel, false);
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
            UiKit.Set(status, message, 512);
            status.EnableInClassList("ui-note", error);
        }

        private async UniTask Run()
        {
            if (currentFileName.Length == 0) { Report("Откройте или создайте файл."); return; }
            string file = currentFileName;
            string error = interpreter.LoadFile(file, editorInputField.value);
            if (error != null) { Report(error); return; }
            Report("Выполняется…", false);
            var result = await ExecuteScriptAsync(file);
            if (this == null || file != currentFileName) return;
            Report(result.Success ? $"Результат  {result.ReturnValue}" : result.ErrorMessage, !result.Success);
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
            if (string.IsNullOrWhiteSpace(fileName) || fileName.Length > 128)
            {
                Report("Имя файла должно содержать от 1 до 128 символов");
                return;
            }

            if (RiveBuiltInFunctions.IsReserved(fileName))
            {
                Report($"Имя '{fileName}' зарезервировано");
                return;
            }

            bool isExist = await scriptFileManager.ExistsAsync(fileName);

            if (isExist)
            {
                Report($"Файл {fileName} уже существует");
                return;
            }

            currentFileName = fileName;
            nameInput.value = fileName;
            editorInputField.value = "";
            Report("Новый файл  " + fileName, false);
            RefreshFilesList().Forget();

            logger.LogInfo($"Создан новый файл: {fileName}");
        }

        public async UniTaskVoid LoadFile(string fileName)
        {
            if (RiveBuiltInFunctions.IsReserved(fileName))
            {
                Report($"Нельзя редактировать зарезервированное имя '{fileName}'");
                return;
            }

            bool isExist = await scriptFileManager.ExistsAsync(fileName);
            if (!isExist)
            {
                Report($"Файл {fileName} не найден");
                return;
            }

            var content = await scriptFileManager.LoadAsync(fileName);
            if (content == null || content.Length > RiveParser.MaxSourceLength)
            {
                Report("Файл недоступен или превышает ограничение длины.");
                return;
            }
            currentFileName = fileName;
            nameInput.value = fileName;
            editorInputField.value = content;
            string error = interpreter.LoadFile(fileName, content);
            Report(error ?? fileName, error != null);
            RefreshFilesList().Forget();

            logger.LogInfo($"Загружен файл: {fileName}");
        }

        public void SaveCurrentFile() => Save().Forget();

        private async UniTask Save()
        {
            if (string.IsNullOrEmpty(currentFileName))
            {
                Report("Нет открытого файла для сохранения");
                return;
            }

            if (RiveBuiltInFunctions.IsReserved(currentFileName))
            {
                Report($"Нельзя сохранить файл с зарезервированным именем '{currentFileName}'");
                return;
            }

            string content = editorInputField.value;
            string file = currentFileName;
            try
            {
                await scriptFileManager.SaveAsync(file, content);
                if (this == null) return;
                string error = interpreter.LoadFile(file, content);
                RefreshFilesList().Forget();
                Report(error ?? "Сохранено  " + file, error != null);
            }
            catch (Exception ex) { Report(ex.Message); }
        }

        public async UniTaskVoid DeleteFile(string fileName)
        {
            if (RiveBuiltInFunctions.IsReserved(fileName))
            {
                Report($"Нельзя удалить зарезервированное имя '{fileName}'");
                return;
            }

            await scriptFileManager.DeleteAsync(fileName);
            interpreter.UnloadFile(fileName);

            if (currentFileName == fileName)
            {
                ClearEditor();
            }

            RefreshFilesList().Forget();
            logger.LogInfo($"Удален файл: {fileName}");
        }

        public void ClearEditor()
        {
            editorInputField.value = "";
            currentFileName = "";
            nameInput.value = "";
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
                        ErrorMessage = $"Файл {fileName} не найден"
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
                    Report($"Скрипт '{fileName}' не загружен: имя стало зарезервированным, сохраните его под другим именем");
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
