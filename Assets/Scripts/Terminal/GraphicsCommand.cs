using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace TheRavine.Base
{
    public sealed class GraphicsCommand : ICommand
    {
        public string Name => "~graphics";
        public string ShortName => "~gfx";
        public string Description => "Графика: scale native|quality|balanced|performance, tone project|neutral|aces|agx, ao off|ssao|low|medium|high. Сброс: preset для параметра, ~gfx reset для всех";
        private double nextChange;

        public UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            if (Application.isBatchMode || !ServiceLocator.Services.TryGet(out GlobalSettingsController controller))
                return UniTask.CompletedTask;
            if (args.Length != 1)
            {
                if (Time.unscaledTimeAsDouble < nextChange) return UniTask.CompletedTask;
                var settings = controller.GetCurrent().Clone();
                if (args.Length == 2 && args[1] == "reset")
                    settings.SelectPreset((GraphicsPreset)settings.qualityLevel);
                else if (args.Length != 3 || !GraphicsOptions.TrySet(settings, args[1], args[2]))
                {
                    context.Display(Description);
                    return UniTask.CompletedTask;
                }
                nextChange = Time.unscaledTimeAsDouble + 0.5;
                controller.Update(s => s.CopyFrom(settings));
            }
            var options = new GraphicsOptions(controller.GetCurrent());
            var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            var scale = pipeline == null ? 1f : pipeline.renderScale;
            context.Display($"{options.Preset} · {options.Scale} ({scale:P0}) · {options.Tone} · AO {options.Ambient}");
            if (args.Length == 1 && RenderPipelineManager.currentPipeline is UniversalRenderPipeline urp)
            {
                context.Display($"URP: {urp.activeUpscalerName}");
                context.Display($"Доступны: {string.Join(", ", urp.availableUpscalerIds)}");
            }
            return UniTask.CompletedTask;
        }
    }
}
