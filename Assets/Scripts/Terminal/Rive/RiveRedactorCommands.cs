using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;

namespace TheRavine.Base
{
    public class ExecuteScriptCommand : ICommand
    {
        public string Name => "~execute";
        public string ShortName => "~ex";
        public string Description => "Выполняет скрипт: ~execute <filename> [args...]";

        public async UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            if (args.Length < 2)
            {
                context.Display("Использование: ~execute <filename> [args...]");
                return;
            }

            var fileName = args[1];
            var scriptArgs = new List<int>();

            for (int i = 2; i < args.Length; i++)
            {
                if (int.TryParse(args[i], out int arg))
                {
                    scriptArgs.Add(arg);
                }
                else
                {
                    context.Display($"Неверный аргумент: {args[i]} (ожидается число)");
                    return;
                }
            }

            bool isBuiltIn = RiveBuiltInFunctions.IsBuiltIn(fileName);
            bool isExist = await context.scriptFileManager.ExistsAsync(fileName);

            if (!isBuiltIn && !isExist)
            {
                context.Display($"Файл {fileName} не найден");
                return;
            }

            try
            {
                context.Display(String.Join(" ", scriptArgs));
                
                var objArgs = new object[scriptArgs.Count];
                for (int i = 0; i < scriptArgs.Count; i++) objArgs[i] = scriptArgs[i];
                var result = await context.ScriptInterpreter.ExecuteScriptAsync(fileName, objArgs);
                
                if (result.Success)
                {
                    context.Display($"{fileName}: {result.ReturnValue.ToRiveString()}");
                }
                else
                {
                    context.DisplayPlain($"Ошибка выполнения скрипта {fileName}: {result.ErrorMessage}");
                }
            }
            catch (Exception ex)
            {
                context.Display($"Критическая ошибка при выполнении скрипта {fileName}: {ex.Message}");
            }
        }
    }

    public class ScheduleScriptCommand : ICommand
    {
        private const string Usage = "~every <мс> <скрипт> [args...]";

        public string Name => "~every";
        public string ShortName => "~ev";
        public string Description => "Повторяет скрипт через интервал, без аргументов показывает список: " + Usage;

        public UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            RiveRuntime runtime = context.ScriptInterpreter;
            if (args.Length == 1)
            {
                context.Display($"Выполняется скриптов: {runtime.ActiveRuns}, по расписанию: {runtime.Schedules.Count}");
                foreach (RiveSchedule schedule in runtime.Schedules)
                    context.Display($"  {schedule.FileName}: каждые {schedule.IntervalMs} мс, запусков {schedule.Runs}, пропущено {schedule.Skipped}");
                return UniTask.CompletedTask;
            }

            if (args.Length < 3 || args.Length - 3 > RiveParser.MaxCallArguments ||
                DebugCommandArgs.ParseBounded(args[1], RiveRuntime.MinScheduleIntervalMs, RiveRuntime.MaxScheduleIntervalMs, out int interval) != DebugArgError.None)
            {
                context.Display($"Использование: {Usage}, интервал {RiveRuntime.MinScheduleIntervalMs}..{RiveRuntime.MaxScheduleIntervalMs}");
                return UniTask.CompletedTask;
            }

            var values = new int[args.Length - 3];
            for (int i = 0; i < values.Length; i++)
            {
                if (int.TryParse(args[i + 3], out values[i])) continue;
                context.Display($"Неверный аргумент: {args[i + 3]} (ожидается число)");
                return UniTask.CompletedTask;
            }

            context.Display($"Скрипт {args[2]} повторяется каждые {interval} мс. Остановить: ~stop {args[2]}");
            string error = runtime.StartSchedule(args[2], interval, values,
                (name, message) => context.DisplayPlain($"Повтор {name} остановлен: {message}"));
            if (error != null) context.DisplayPlain($"Повтор не запущен: {error}");
            return UniTask.CompletedTask;
        }
    }

    public class StopScriptCommand : ICommand
    {
        public string Name => "~stop";
        public string ShortName => "~stp";
        public string Description => "Останавливает повтор скрипта или все скрипты: ~stop <скрипт>, ~stop all";

        public UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            if (args.Length != 2)
            {
                context.Display("Использование: ~stop <скрипт>, ~stop all");
                return UniTask.CompletedTask;
            }

            if (args[1] == "all")
            {
                context.ScriptInterpreter.CancelAll();
                context.Display("Все скрипты остановлены");
                return UniTask.CompletedTask;
            }

            context.Display(context.ScriptInterpreter.StopSchedule(args[1])
                ? $"Повтор {args[1]} остановлен"
                : $"Скрипт {args[1]} не повторяется");
            return UniTask.CompletedTask;
        }
    }

    public class EditorCommand : ICommand
    {
        public string Name => "~editor";
        public string ShortName => "~edr";
        public string Description => "Управляет редактором скриптов: ~editor <on/off>";

        public async UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            await UniTask.Yield();
            if (args.Length < 2)
            {
                var status = context.ScriptEditor.IsEditorActive() ? "включен" : "выключен";
                context.Display($"Редактор скриптов {status}. Использование: ~editor <on/off>");
                return;
            }

            var action = args[1].ToLower();

            switch (action)
            {
                case "on":
                    context.ScriptEditor.SetEditorActive(true);
                    context.Display("Редактор скриптов включен");
                    break;
                case "off":
                    context.ScriptEditor.SetEditorActive(false);
                    context.Display("Редактор скриптов выключен");
                    break;
                default:
                    context.Display("Использование: ~editor <on/off>");
                    break;
            }
        }
    }

    public class EditFileCommand : ICommand
    {
        public string Name => "~edit";
        public string ShortName => "~edt";
        public string Description => "Открывает файл для редактирования: ~edit <filename>";

        public async UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            if (args.Length < 2)
            {
                context.Display("Использование: ~edit <filename>");
                return;
            }

            var fileName = args[1];

            if (RiveBuiltInFunctions.IsReserved(fileName))
            {
                context.Display($"Нельзя редактировать зарезервированное имя '{fileName}'");
                return;
            }

            if (!context.ScriptEditor.IsEditorActive())
            {
                context.ScriptEditor.SetEditorActive(true);
            }

            bool isExist = await context.scriptFileManager.ExistsAsync(fileName);
            if (isExist)
            {
                context.ScriptEditor.LoadFile(fileName).Forget();
                context.Display($"Файл {fileName} загружен для редактирования");
            }
            else
            {
                context.ScriptEditor.CreateNewFile(fileName).Forget();
                context.Display($"Создан новый файл {fileName} для редактирования");
            }
        }
    }

    public class ScriptInfoCommand : ICommand
    {
        public string Name => "~file";
        public string ShortName => "~f";
        public string Description => "Скрипты: ~file [list/info <filename>/builtin/samples/restore <filename>], restore возвращает готовому скрипту исходный текст";

        public async UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            if (args.Length == 1)
            {
                var files = await context.scriptFileManager.ListIdsAsync();
                var builtInCount = context.ScriptInterpreter.GetBuiltInFunctionNames().Count;
                context.Display($"Доступно скриптов: {files.Count}");
                context.Display($"Встроенных функций: {builtInCount}");
                context.Display("Используйте: ~file list | ~file builtin | ~file samples");
                return;
            }

            var action = args[1].ToLower();

            switch (action)
            {
                case "list":
                    var files = await context.scriptFileManager.ListIdsAsync();
                    if (files.Count == 0)
                    {
                        context.Display("Нет сохраненных скриптов");
                    }
                    else
                    {
                        context.Display("Список скриптов:");
                        foreach (var file in files)
                        {
                            context.Display($"  - {file}");
                        }
                    }
                    break;

                case "builtin":
                    var builtIns = context.ScriptInterpreter.GetBuiltInFunctionNames();
                    context.Display("Встроенные функции:");
                    foreach (var func in builtIns)
                    {
                        context.Display($"  - {func}");
                    }
                    context.Display("Датчики мира, sense(имя):");
                    context.Display("  " + string.Join(", ", context.ScriptInterpreter.GetSensorNames()));
                    break;

                case "samples":
                    context.Display("Готовые скрипты, их можно менять и удалять. Открыть: ~edit <имя>, вернуть исходный текст: ~file restore <имя>");
                    foreach (var sample in RiveSamples.LoadAll(UnityEngine.Debug.isDebugBuild))
                        context.DisplayPlain($"  {sample.Key}: {RiveSamples.Describe(sample.Value)}");
                    break;

                case "restore":
                    if (args.Length != 3)
                    {
                        context.Display("Использование: ~file restore <filename>");
                        return;
                    }

                    if (!RiveSamples.LoadAll(UnityEngine.Debug.isDebugBuild).TryGetValue(args[2], out var original))
                    {
                        context.DisplayPlain($"Готового скрипта {args[2]} нет, список: ~file samples");
                        return;
                    }

                    // An open editor would save the old text over the restored one.
                    if (context.ScriptEditor.GetCurrentFileName() == args[2])
                    {
                        context.DisplayPlain($"Скрипт {args[2]} открыт в редакторе, сначала закройте его: ~close");
                        return;
                    }

                    await context.scriptFileManager.SaveAsync(args[2], original);
                    context.ScriptInterpreter.LoadFile(args[2], original);
                    context.DisplayPlain($"Скрипт {args[2]} возвращён к исходному тексту");
                    break;

                case "info":
                    if (args.Length < 3)
                    {
                        context.Display("Использование: ~file info <filename>");
                        return;
                    }

                    var fileName = args[2];
                    var fileInfo = context.ScriptInterpreter.GetFileInfo(fileName);

                    if (!fileInfo.IsLoaded && !fileInfo.IsBuiltIn)
                    {
                        context.Display($"Файл {fileName} не найден");
                        return;
                    }

                    if (fileInfo.IsBuiltIn)
                    {
                        context.Display($"Встроенная функция: {fileName}");
                        context.Display("Параметры: переменное количество");
                        return;
                    }

                    var content = await context.scriptFileManager.LoadAsync(fileName);
                    var lines = content?.Split('\n').Length ?? 0;
                    context.Display($"Файл: {fileName}");
                    context.Display($"Строк: {lines}");

                    if (fileInfo.Parameters.Count > 0)
                    {
                        context.Display($"Параметры: ({string.Join(", ", fileInfo.Parameters)})");
                    }
                    break;

                default:
                    context.Display("Использование: ~file [list/info <filename>/builtin/samples/restore <filename>]");
                    break;
            }
        }
    }
    
    public class DeleteScriptCommand : ICommand
    {
        public string Name => "~delete";
        public string ShortName => "~del";
        public string Description => "Удаляет что-то: ~delete [file <filename>]";

        public async UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            if (args.Length < 3)
            {
                context.Display("Использование: ~delete [file <filename>]");
                return;
            }

            var action = args[1].ToLower();

            switch (action)
            {
                case "file":
                    var fileName = args[2];

                    if (RiveBuiltInFunctions.IsReserved(fileName))
                    {
                        context.Display($"Нельзя удалить зарезервированное имя '{fileName}'");
                        return;
                    }

                    bool isExist = await context.scriptFileManager.ExistsAsync(fileName);
                    if (!isExist)
                    {
                        context.Display($"Файл {fileName} не найден");
                        return;
                    }

                    await context.scriptFileManager.DeleteAsync(fileName);
                    context.ScriptInterpreter.UnloadFile(fileName);
                    context.ScriptInterpreter.StopSchedule(fileName);
                    if (context.ScriptInterpreter.RemoveHandlers(null, fileName) > 0)
                        await context.scriptFileManager.SaveHandlersAsync(context.ScriptInterpreter.Handlers);

                    if (context.ScriptEditor.GetCurrentFileName() == fileName)
                    {
                        context.ScriptEditor.ClearEditor();
                    }

                    context.Display($"Файл {fileName} удален");
                    break;

                default:
                    context.Display("Использование: ~delete [file <filename>]");
                    break;
            }
        }
    }

    public class SaveScriptCommand : ICommand
    {
        public string Name => "~save";
        public string ShortName => "~sv";
        public string Description => "Сохраняет текущий файл в редакторе: ~save";

        public async UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            if (!context.ScriptEditor.IsEditorActive())
            {
                context.Display("Редактор не активен. Используйте ~editor on");
                return;
            }

            if (string.IsNullOrEmpty(context.ScriptEditor.GetCurrentFileName()))
            {
                context.Display("Нет открытого файла для сохранения");
                return;
            }

            var fileName = context.ScriptEditor.GetCurrentFileName();

            if (RiveBuiltInFunctions.IsReserved(fileName))
            {
                context.Display($"Нельзя сохранить файл с зарезервированным именем '{fileName}'");
                return;
            }

            try
            {
                var content = context.ScriptEditor.GetCurrentContent();

                await context.scriptFileManager.SaveAsync(fileName, content);
                string error = context.ScriptInterpreter.LoadFile(fileName, content);
                context.DisplayPlain(error == null
                    ? "Файл сохранен успешно"
                    : $"Файл сохранен, но не разобран, работает прежняя версия: {error}");
            }
            catch (Exception ex)
            {
                context.Display($"Ошибка сохранения: {ex.Message}");
            }
        }
    }

    public class NewScriptCommand : ICommand
    {
        public string Name => "~new";
        public string ShortName => "~n";
        public string Description => "Создает новый скрипт: ~new <filename>";

        public async UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            if (args.Length < 2)
            {
                context.Display("Использование: ~new <filename>");
                return;
            }

            var fileName = args[1];

            if (RiveBuiltInFunctions.IsReserved(fileName))
            {
                context.Display($"Имя '{fileName}' зарезервировано");
                return;
            }

            bool isExist = await context.scriptFileManager.ExistsAsync(fileName);
            if (isExist)
            {
                context.Display($"Файл {fileName} уже существует. Используйте ~edit {fileName} для редактирования");
                return;
            }

            if (!context.ScriptEditor.IsEditorActive())
            {
                context.ScriptEditor.SetEditorActive(true);
            }

            context.ScriptEditor.CreateNewFile(fileName).Forget();
            context.Display($"Создан новый файл {fileName}");
        }
    }

    public class CloseScriptCommand : ICommand
    {
        public string Name => "~close";
        public string ShortName => "~cs";
        public string Description => "Закрывает текущий файл в редакторе: ~close";

        public UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            if (!context.ScriptEditor.IsEditorActive())
            {
                context.Display("Редактор не активен");
                return UniTask.CompletedTask;
            }

            if (string.IsNullOrEmpty(context.ScriptEditor.GetCurrentFileName()))
            {
                context.Display("Нет открытого файла");
                return UniTask.CompletedTask;
            }

            var fileName = context.ScriptEditor.GetCurrentFileName();
            context.ScriptEditor.ClearEditor();
            context.Display($"Файл {fileName} закрыт");
            
            return UniTask.CompletedTask;
        }
    }
}