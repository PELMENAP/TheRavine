using Cysharp.Threading.Tasks;

namespace TheRavine.Base
{
    public class SkillGraphCommand : IValidatedCommand
    {
        public string Name => "~skills";
        public string ShortName => "~sk";
        public string Description => "Открывает или закрывает граф навыков: ~skills";

        public bool Validate(CommandContext context)
        {
            if (SkillGraphPanel.TryGetLocalGraph(out _)) return true;

            context.Display("Игрок ещё не инициализирован");
            return false;
        }

        public UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            SkillGraphPanel.ToggleFromTerminal();
            return UniTask.CompletedTask;
        }
    }
}
