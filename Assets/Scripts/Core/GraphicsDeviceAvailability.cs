using UnityEngine;
using UnityEngine.Rendering;

namespace TheRavine.Base
{
    // What the visual layers may allocate. A dedicated server or a -nographics run has a Null device: no buffer, render texture,
    // camera or draw is created for it, while the data the simulation owns (chunks, soil, splash events) is still produced.
    public static class GraphicsDeviceAvailability
    {
#if UNITY_SERVER
        public static bool HasDevice => false;
#else
        public static bool HasDevice => Allows(SystemInfo.graphicsDeviceType, true);
#endif
        public static bool CanCompute => HasDevice && SystemInfo.supportsComputeShaders;

        public static bool Allows(GraphicsDeviceType device, bool supportsCompute) => device != GraphicsDeviceType.Null && supportsCompute;
    }
}
