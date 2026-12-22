using System.Collections.Generic;
using System.Globalization;
using Cysharp.Threading.Tasks;

namespace TheRavine.Base
{
    public class HandleEventCommand : ICommand
    {
        private const string Usage = "~on <событие> <скрипт> [args...]";

        public string Name => "~on";
        public string ShortName => "~on";
        public string Description => "Запускает скрипт, когда происходит событие, и помнит это между запусками игры; без аргументов список: " + Usage;

        public async UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            RiveRuntime runtime = context.ScriptInterpreter;
            if (args.Length == 1)
            {
                context.Display("События:");
                foreach (RiveEvent e in runtime.Events) context.Display($"  {e.Name}: {e.Description}");
                context.Display($"Обработчики: {runtime.Handlers.Count} из {RiveRuntime.MaxHandlers}");
                foreach (RiveHandler handler in runtime.Handlers)
                    context.DisplayPlain($"  {handler.EventName} -> {handler.FileName} {string.Join(" ", handler.Args)}: запусков {handler.Runs}, пропущено {handler.Skipped}");
                return;
            }

            if (args.Length < 3)
            {
                context.Display($"Использование: {Usage}. Список событий: ~on");
                return;
            }

            var values = new int[args.Length - 3];
            for (int i = 0; i < values.Length; i++)
            {
                if (int.TryParse(args[i + 3], NumberStyles.Integer, CultureInfo.InvariantCulture, out values[i])) continue;
                context.DisplayPlain($"Неверный аргумент: {args[i + 3]} (ожидается число)");
                return;
            }

            if (!runtime.IsFileLoaded(args[2]))
            {
                context.DisplayPlain($"Скрипт {args[2]} не найден или не разобран");
                return;
            }

            string error = runtime.AddHandler(args[1], args[2], values);
            if (error != null)
            {
                context.DisplayPlain($"Обработчик не добавлен: {error}");
                return;
            }

            await context.scriptFileManager.SaveHandlersAsync(runtime.Handlers);
            context.DisplayPlain($"{args[1]} -> {args[2]}. Убрать: ~off {args[2]}");
        }
    }

    public class ForgetEventCommand : ICommand
    {
        public string Name => "~off";
        public string ShortName => "~off";
        public string Description => "Убирает обработчики события или скрипта: ~off <событие или скрипт>, ~off all";

        public async UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            if (args.Length != 2)
            {
                context.Display("Использование: ~off <событие или скрипт>, ~off all");
                return;
            }

            RiveRuntime runtime = context.ScriptInterpreter;
            int removed = args[1] == "all"
                ? runtime.RemoveHandlers(null, null)
                : runtime.RemoveHandlers(args[1], null) + runtime.RemoveHandlers(null, args[1]);
            if (removed > 0) await context.scriptFileManager.SaveHandlersAsync(runtime.Handlers);
            context.Display($"Убрано обработчиков: {removed}");
        }
    }
}
