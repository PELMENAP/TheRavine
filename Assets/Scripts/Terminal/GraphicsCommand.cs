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
        public string Description => "Графика: scale native|quality|balanced|performance, tone project|neutral|aces|agx, ao off|ssao|low|medium|high, ssr off|half|full, ssr surfaces opaque|transparent, gi off|scgi|probes (эксперимент, не сохраняется), gi trace on|off, vis [stats|reset|baseline|no_frustum|no_gpu|no_horizon|no_proj|no_spatial|no_agent3d|<key> <val>]. Сброс: preset для параметра, ~gfx reset для всех";
        private double nextChange;
        private double nextResolution, nextSurfaces;

        public UniTask ExecuteAsync(string[] args, CommandContext context)
        {
            if (Application.isBatchMode || !GraphicsDeviceAvailability.HasDevice || !ServiceLocator.Services.TryGet(out GlobalSettingsController controller) || controller.Graphics == null)
                return UniTask.CompletedTask;
            if (args.Length >= 2 && args[1] == "vis")
            {
                if (args.Length == 3 && args[2] == "stats")
                {
                    context.Display(controller.Graphics.VisibilityStatus);
                    context.Display(VisibilityDiagnostics.FormatSummary());
                    return UniTask.CompletedTask;
                }
                if (args.Length == 3 && args[2] == "reset")
                {
                    controller.Graphics.ResetVisibility();
                }
                else if (args.Length == 3)
                {
                    if (!controller.Graphics.SetVisibilityMode(args[2]))
                    {
                        context.Display(Description);
                        return UniTask.CompletedTask;
                    }
                }
                else if (args.Length == 4)
                {
                    if (!controller.Graphics.SetVisibilityOverride(args[2], args[3]))
                    {
                        context.Display(Description);
                        return UniTask.CompletedTask;
                    }
                }
                else if (args.Length != 2)
                {
                    context.Display(Description);
                    return UniTask.CompletedTask;
                }
                context.Display(controller.Graphics.VisibilityStatus);
                if (VisibilityDiagnostics.Enabled) context.Display(VisibilityDiagnostics.FormatSummary());
                return UniTask.CompletedTask;
            }
            if (args.Length >= 2 && args[1] == "ssr")
            {
                if (args.Length == 4 && args[2] == "surfaces")
                {
                    if (!ReflectionResolver.TryParse(args[3], out var surfaces))
                    {
                        context.Display(Description);
                        return UniTask.CompletedTask;
                    }
                    if (!Allow(ref nextSurfaces, context)) return UniTask.CompletedTask;
                    controller.Graphics.SetReflectionSurfaces(surfaces);
                }
                else if (args.Length == 3 && args[2] is "off" or "half" or "full")
                {
                    if (!Allow(ref nextResolution, context)) return UniTask.CompletedTask;
                    controller.Graphics.SetReflections(args[2] switch
                    {
                        "half" => ReflectionChoice.Half,
                        "full" => ReflectionChoice.Full,
                        _ => ReflectionChoice.Off
                    });
                }
                else if (args.Length != 2)
                {
                    context.Display(Description);
                    return UniTask.CompletedTask;
                }
                context.Display(controller.Graphics.ReflectionStatus);
                return UniTask.CompletedTask;
            }
            if (args.Length == 4 && args[1] == "gi" && args[2] == "trace" && (args[3] == "on" || args[3] == "off"))
            {
                string path = controller.Graphics.SetTrace(args[3] == "on");
                context.Display(path != null ? $"Трасса: {path}" : "Трасса остановлена");
                return UniTask.CompletedTask;
            }
            if (args.Length is 2 or 3 && args[1] == "gi")
            {
                if (args.Length == 3 && (!LightingResolver.TryParse(args[2], out var mode) || !controller.Graphics.SetLighting(mode)))
                {
                    context.Display(Description);
                    return UniTask.CompletedTask;
                }
                DisplayLighting(controller, context);
                return UniTask.CompletedTask;
            }
            if (args.Length != 1)
            {
                if (Time.unscaledTimeAsDouble < nextChange) return UniTask.CompletedTask;
                if (args.Length == 2 && args[1] == "reset")
                    controller.Update(s => s.SelectPreset((GraphicsPreset)s.qualityLevel));
                else
                {
                    if (args.Length != 3 || !GraphicsOptions.TrySet(controller.GetCurrent().Clone(), args[1], args[2]))
                    {
                        context.Display(Description);
                        return UniTask.CompletedTask;
                    }
                    string key = args[1], value = args[2];
                    controller.Update(s => GraphicsOptions.TrySet(s, key, value));
                }
                nextChange = Time.unscaledTimeAsDouble + 0.5;
            }
            var options = new GraphicsOptions(controller.GetCurrent());
            context.Display($"Requested {options.Preset} · scale {options.RequestedScale} → {options.Scale} · " +
                $"tone {options.RequestedTone} → {options.Tone} · AO {options.RequestedAmbient} → {options.Ambient} · shadows {options.Shadows}");
            context.Display(controller.Graphics is ClientGraphics client ? client.Status : "Effective graphics unknown");
            if (args.Length == 1 && RenderPipelineManager.currentPipeline is UniversalRenderPipeline urp)
            {
                context.Display($"URP: {urp.activeUpscalerName}");
                context.Display($"Доступны: {string.Join(", ", urp.availableUpscalerIds)}");
            }
            if (args.Length == 1)
            {
                DisplayLighting(controller, context);
                context.Display(controller.Graphics.ReflectionStatus);
                context.Display(controller.Graphics.VisibilityStatus);
            }
            return UniTask.CompletedTask;
        }

        private static bool Allow(ref double next, CommandContext context)
        {
            double now = Time.unscaledTimeAsDouble;
            if (now < next)
            {
                context.Display($"Слишком часто, повторите через {next - now:F1} с");
                return false;
            }
            next = now + 0.5;
            return true;
        }

        private static void DisplayLighting(GlobalSettingsController controller, CommandContext context)
        {
            var graphics = controller.Graphics;
            context.Display($"GI: {graphics.Lighting}");
            if (!string.IsNullOrEmpty(graphics.LightingDetail)) context.Display(graphics.LightingDetail);
        }
    }
}
