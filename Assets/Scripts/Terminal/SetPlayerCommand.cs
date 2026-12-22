#if UNITY_EDITOR || UNITY_ASSERTIONS || UNITY_ENABLE_CHECKS
using System;
using System.Collections.Generic;
using TMPro;
using Cysharp.Threading.Tasks;
using UnityEngine;


using TheRavine.Generator;
using TheRavine.EntityControl;

namespace TheRavine.Base
{
    public static class DebugCommandGate
    {
        public static bool TryEnter(CommandContext context)
        {
            if (!Debug.isDebugBuild) return false;
            if (WorldAuthority.IsSoloAuthority)
                return true;

            context.Display("Отладочные команды недоступны в общей сессии");
            return false;
        }
    }

    public class TeleportCommand : IValidatedCommand
    {
        public string Name => "~tp";
        public string ShortName => "~tp";
        private const string Usage = "~tp <x> <z> | ~tp <x> <y> <z>";
        public string Description => "Телепортирует игрока на поверхность или на высоту y, ~ и ~10 отсчитываются от тела: " + Usage;

        public bool Validate(CommandContext context)
        {
            if (!DebugCommandGate.TryEnter(context))
                return false;

            if (context.PlayersData == null || context.PlayersData.Count < 1)
            {
                context.Display("Игрок ещё не инициализирован");
                return false;
            }
            return true;
        }

        public UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            if (!DebugCommandText.TryGetLocalPlayer(context, out PlayerEntity player))
                return UniTask.CompletedTask;

            Vector3 at = player.GetEntityComponent<TransformComponent>().GetEntityPosition();
            DebugArgError error = DebugCommandArgs.ParseTeleport(args, at.x, at.y, at.z, out float x, out float? y, out float z);
            if (error != DebugArgError.None)
            {
                context.Display(DebugCommandText.Describe(error, Usage));
                return UniTask.CompletedTask;
            }
            if (!player.Teleport(x, z, y))
            {
                context.Display("Телепорт доступен только хосту");
                return UniTask.CompletedTask;
            }
            at = player.GetEntityComponent<TransformComponent>().GetEntityPosition();
            context.Display($"Выполнен телепорт: x {at.x:F1}, y {at.y:F1}, z {at.z:F1}");
            return UniTask.CompletedTask;
        }
    }
    public class SetValueCommand : IValidatedCommand
    {
        public string Name => "~set";
        public string ShortName => "~s";
        public string Description => "Устанавливает числовые параметры игрока: ~set i speed <0..100>";
        public bool Validate(CommandContext context)
        {
            if (!DebugCommandGate.TryEnter(context))
                return false;

            if (context.PlayersData == null || context.PlayersData.Count < 1)
            {
                context.Display("Игрок ещё не инициализирован");
                return false;
            }
            return true;
        }

        public UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            if (args.Length < 4 || args[1] != "i")
            {
                context.Display($"Использование: {Name} i speed <0..100>");
                return UniTask.CompletedTask;
            }
            if (!int.TryParse(args[3], out var val) || val < 0)
            {
                context.Display("Недопустимое значение");
                return UniTask.CompletedTask;
            }

            switch (args[2])
            {
                case "speed":
                    if (DebugCommandText.TryGetLocalPlayer(context, out PlayerEntity player)) ApplySpeed(player, val, context);
                    break;
                default:
                    context.Display("Неизвестный параметр");
                    break;
            }

            return UniTask.CompletedTask;
        }

        private void ApplySpeed(AEntity player, int value, CommandContext context)
        {
            if (value > 100)
            {
                context.Display("Превышен лимит скорости");
                return;
            }
            player.GetEntityComponent<MovementComponent>().SetBaseSpeed(value);
            context.Display($"Скорость игрока установлена: {value}");
        }
    }
}
#endif
