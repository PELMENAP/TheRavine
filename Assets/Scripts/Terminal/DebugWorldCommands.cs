#if UNITY_EDITOR || UNITY_ASSERTIONS || UNITY_ENABLE_CHECKS
using Cysharp.Threading.Tasks;
using Unity.Mathematics;
using UnityEngine;

using TheRavine.EntityControl;
using TheRavine.Extensions;
using TheRavine.Inventory;

namespace TheRavine.Base
{
    internal static class DebugCommandText
    {
        public static string Describe(DebugArgError error, string usage)
        {
            switch (error)
            {
                case DebugArgError.NotNumber: return "Ожидалось целое число. Использование: " + usage;
                case DebugArgError.OutOfRange: return "Значение вне допустимого диапазона. Использование: " + usage;
                case DebugArgError.BadId: return "Недопустимый идентификатор предмета. Использование: " + usage;
                case DebugArgError.TooMany: return "Слишком много аргументов. Использование: " + usage;
                default: return "Использование: " + usage;
            }
        }

        public static bool TryGetLocalPlayer(CommandContext context, out PlayerEntity player)
        {
            player = null;
            if (WorldAuthority.TryGetLocalClientId(out ulong localId) && ServiceLocator.Players.TryGetPlayerById(localId, out AEntity local))
                player = local as PlayerEntity;
            if (player == null && context.PlayersData != null && context.PlayersData.Count > 0)
                player = context.PlayersData[0] as PlayerEntity;
            return player != null;
        }
    }

    public class GiveCommand : IValidatedCommand
    {
        private const string Usage = "~give <itemId> [количество]";

        public string Name => "~give";
        public string ShortName => "~gv";
        public string Description => "Выдаёт предмет в инвентарь игрока: " + Usage;

        public bool Validate(CommandContext context)
        {
            if (!DebugCommandGate.TryEnter(context))
                return false;

            if (!DebugCommandText.TryGetLocalPlayer(context, out _))
            {
                context.Display("Игрок ещё не инициализирован");
                return false;
            }
            return true;
        }

        public UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            DebugArgError error = DebugCommandArgs.ParseGive(args, out string itemId, out int amount);
            if (error != DebugArgError.None)
            {
                context.Display(DebugCommandText.Describe(error, Usage));
                return UniTask.CompletedTask;
            }

            if (!ServiceLocator.Services.TryGet(out IInventoryLayoutRules rules) || !ServiceLocator.Services.TryGet(out IInventoryGrant grant))
            {
                context.Display("Инвентарь недоступен");
                return UniTask.CompletedTask;
            }

            IInventoryItemInfo info = rules.FindItem(itemId);
            if (info == null)
            {
                context.Display($"Неизвестный предмет: {itemId}");
                return UniTask.CompletedTask;
            }

            if (DebugCommandArgs.CheckStack(amount, info.maxItemsInInventorySlot) != DebugArgError.None)
            {
                context.Display($"Количество должно быть от 1 до {info.maxItemsInInventorySlot}");
                return UniTask.CompletedTask;
            }

            context.Display(grant.TryGrant(info, amount)
                ? $"Выдано: {info.id} x{amount}"
                : "Нет места в инвентаре");
            return UniTask.CompletedTask;
        }
    }

    public class SpawnCommand : IValidatedCommand
    {
        private const string Usage = "~spawn <1..64>";
        private const float Spread = 6f;

        public string Name => "~spawn";
        public string ShortName => "~spn";
        public string Description => "Создаёт обычных агентов рядом с игроком: " + Usage;

        public bool Validate(CommandContext context)
        {
            if (!DebugCommandGate.TryEnter(context))
                return false;

            if (!DebugCommandText.TryGetLocalPlayer(context, out _))
            {
                context.Display("Игрок ещё не инициализирован");
                return false;
            }
            return true;
        }

        public UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            DebugArgError error = DebugCommandArgs.ParseSpawn(args, out int count);
            if (error != DebugArgError.None)
            {
                context.Display(DebugCommandText.Describe(error, Usage));
                return UniTask.CompletedTask;
            }

            if (!DebugCommandText.TryGetLocalPlayer(context, out PlayerEntity player) ||
                !ServiceLocator.Services.TryGet(out ColonyPopulation population) ||
                !ServiceLocator.Services.TryGet(out ColonyRegistry colonies))
            {
                context.Display("Популяция недоступна");
                return UniTask.CompletedTask;
            }

            Vector3 at = player.GetEntityComponent<TransformComponent>().GetEntityPosition();
            ColonyState colony = colonies.Nearest(new float2(at.x, at.z));
            if (colony == null)
            {
                context.Display("Нет колонии для новых агентов");
                return UniTask.CompletedTask;
            }

            int spawned = 0;
            for (int i = 0; i < count; i++)
            {
                Vector2 offset = RavineRandom.GetInsideCircle(Spread);
                if (population.SpawnEntity(new Vector3(at.x + offset.x, at.y, at.z + offset.y), colony) == null) break;
                spawned++;
            }

            context.Display($"Создано агентов: {spawned} из {count}");
            return UniTask.CompletedTask;
        }
    }
}
#endif
