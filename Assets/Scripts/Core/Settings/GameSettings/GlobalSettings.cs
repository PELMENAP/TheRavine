using MemoryPack;
using System;
namespace TheRavine.Base
{
    [MemoryPackable]
    public partial class GlobalSettings : IEquatable<GlobalSettings>
    {
        public int qualityLevel = (int)GraphicsPreset.Default;
        public bool enableShadows = true;
        public bool enableParticles = true;
        public bool enableProfiling = false;
        public ControlType controlType = ControlType.Personal;


        // GPU settings
        public bool enableGrass = false;
        public bool enableGrassShadows = false;
        public int grassDensityFactor = 5;

        public bool fullscreen = true;
        public int resolutionWidth;
        public int resolutionHeight;
        public bool vSync = false;
        public int targetFps = 60;

        public float masterVolume = 1f;
        public float musicVolume = 1f;
        public float sfxVolume = 1f;

        // MemoryPack stores members by position. Keep the original fields above in order.
        public int graphicsVersion;
        public ScaleChoice scale;
        public ToneChoice tone;
        public AmbientChoice ambient;

        public void NormalizeGraphics()
        {
            if (graphicsVersion == 0)
            {
                qualityLevel = qualityLevel <= 0 ? (int)GraphicsPreset.Low : (int)GraphicsPreset.Default;
                graphicsVersion = GraphicsOptions.Version;
            }
            if ((uint)qualityLevel > (uint)GraphicsPreset.Ultra) qualityLevel = (int)GraphicsPreset.Default;
            if ((uint)scale > (uint)ScaleChoice.Performance) scale = ScaleChoice.Preset;
            if ((uint)tone > (uint)ToneChoice.AgX) tone = ToneChoice.Preset;
            if ((uint)ambient > (uint)AmbientChoice.High || qualityLevel == (int)GraphicsPreset.Low)
                ambient = AmbientChoice.Preset;
        }

        public void SelectPreset(GraphicsPreset preset)
        {
            graphicsVersion = GraphicsOptions.Version;
            qualityLevel = (int)preset;
            scale = ScaleChoice.Preset;
            tone = ToneChoice.Preset;
            ambient = AmbientChoice.Preset;
            NormalizeGraphics();
        }


        public void CopyFrom(GlobalSettings other)
        {
            qualityLevel = other.qualityLevel;
            graphicsVersion = other.graphicsVersion;
            scale = other.scale;
            tone = other.tone;
            ambient = other.ambient;
            enableShadows = other.enableShadows;
            enableParticles = other.enableParticles;
            enableProfiling = other.enableProfiling;
            enableGrass = other.enableGrass;
            enableGrassShadows = other.enableGrassShadows;
            grassDensityFactor = other.grassDensityFactor;
            controlType = other.controlType;
            fullscreen = other.fullscreen;
            resolutionWidth = other.resolutionWidth;
            resolutionHeight = other.resolutionHeight;
            vSync = other.vSync;
            targetFps = other.targetFps;
            masterVolume = other.masterVolume;
            musicVolume = other.musicVolume;
            sfxVolume = other.sfxVolume;
        }

        public GlobalSettings Clone()
        {
            var clone = new GlobalSettings();
            clone.CopyFrom(this);
            return clone;
        }

        public bool Equals(GlobalSettings other)
        {
            if (other == null) return false;
            
            return qualityLevel == other.qualityLevel &&
                   graphicsVersion == other.graphicsVersion &&
                   scale == other.scale && tone == other.tone && ambient == other.ambient &&
                   enableShadows == other.enableShadows &&
                   enableParticles == other.enableParticles &&
                   enableProfiling == other.enableProfiling &&
                   enableGrass == other.enableGrass &&
                   enableGrassShadows == other.enableGrassShadows &&
                   grassDensityFactor == other.grassDensityFactor &&
                   controlType == other.controlType &&
                   fullscreen == other.fullscreen &&
                   resolutionWidth == other.resolutionWidth &&
                   resolutionHeight == other.resolutionHeight &&
                   vSync == other.vSync &&
                   targetFps == other.targetFps &&
                   masterVolume == other.masterVolume &&
                   musicVolume == other.musicVolume &&
                   sfxVolume == other.sfxVolume;
        }
    }

    public enum ControlType
    {
        Personal,
        Mobile
    }
}