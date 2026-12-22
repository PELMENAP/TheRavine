using System;
using System.Collections.Generic;
using TMPro;
using Cysharp.Threading.Tasks;


using TheRavine.Generator;
using TheRavine.EntityControl;

namespace TheRavine.Base
{
    public class RotateCommand : IValidatedCommand
    {
        public string Name => "~rotate";
        public string ShortName => "~rot";
        public string Description => "Поворачивает камеру вокруг игрока: ~rotate <-360..360>";

        public bool Validate(CommandContext context)
        {
            if (!ServiceLocator.Services.TryGet(out CameraInputController _))
            {
                context.Display("Камера игрока ещё не инициализирована");
                return false;
            }
            return true;
        }

        public UniTask ExecuteAsync(string[] args, CommandContext ctx)
        {
            if (args.Length != 2 || !ServiceLocator.Services.TryGet(out CameraInputController view)
                || DebugCommandArgs.ParseFloat(args[1], -360f, 360f, out float angle) != DebugArgError.None)
            {
                ctx.Display("Использование: ~rotate <-360..360>");
                return UniTask.CompletedTask;
            }
            view.Turn(angle);
            ctx.Display($"Камера повёрнута на {angle}°");
            return UniTask.CompletedTask;
        }
    }
}