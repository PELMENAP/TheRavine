using Cysharp.Threading.Tasks;

namespace TheRavine.Base
{
    public class GuideCommand : IValidatedCommand
    {
        public string Name => "~guide";
        public string ShortName => "~gd";
        public string Description => "Подсказки обучения: ~guide on | off | reset";

        public bool Validate(CommandContext context)
        {
            if (UnityEngine.Object.FindAnyObjectByType<GuideLauncher>() != null) return true;

            context.Display("Обучение ещё не готово");
            return false;
        }

        public UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            GuideState state = UnityEngine.Object.FindAnyObjectByType<GuideLauncher>().State;
            switch (args.Length > 1 ? args[1].ToLowerInvariant() : string.Empty)
            {
                case "on":
                    state.SetEnabled(true);
                    context.Display("Подсказки включены");
                    break;
                case "off":
                    state.SetEnabled(false);
                    context.Display("Подсказки выключены");
                    break;
                case "reset":
                    state.Reset();
                    context.Display("Обучение начнётся сначала");
                    break;
                default:
                    context.Display(Description);
                    break;
            }
            return UniTask.CompletedTask;
        }
    }
}
