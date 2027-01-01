using UnityEngine;
using UnityEngine.Rendering;

namespace TheRavine.Base
{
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
