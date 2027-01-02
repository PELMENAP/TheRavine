using System;
using Cysharp.Threading.Tasks;
using TheRavine.Base;
using TheRavine.EntityControl;

namespace TheRavine.Extensions
{
    public static class GestureCommandBus
    {
        public static event Action<string> OnGestureCommand;

        public static void Dispatch(string command) => OnGestureCommand?.Invoke(command);

        internal static async UniTask Route(string name, RiveRuntime runtime, Action<GestureBinding> queue,
            Action<string> terminal, Action<string> error)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > GestureRepository.MaxNameLength) return;
            var binding = HumanMind.Binding(name);
            if (binding != GestureBinding.None) queue(binding);
            else if (int.TryParse(name, out int value)) runtime?.PushInput(value);
            else if (name.StartsWith("rive:", StringComparison.Ordinal))
            {
                string script = name[5..];
                if (runtime == null || !runtime.IsFileLoaded(script))
                {
                    error($"Unknown script: {script}");
                    return;
                }
                var result = await runtime.ExecuteScriptAsync(script);
                if (!result.Success) error(result.ErrorMessage);
            }
            else terminal(name);
        }
    }
}
