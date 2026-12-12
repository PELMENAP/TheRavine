using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Surface Cache GI lives in the URP package as a renderer feature paired with a volume override.
// The types are found by name at run time so the project compiles and the existing lighting keeps working
// on any package, platform or renderer asset that does not carry them. Nothing here is referenced statically.
internal sealed class SurfaceCacheBinding
{
    private const string Marker = "SurfaceCache";
    private static readonly string[] EnableNames = { "enable", "enabled", "isenabled" };

    private Type featureType, overrideType;
    private MemberInfo enableMember;
    private bool resolved;

    public Type FeatureType => featureType;
    public Type OverrideType => overrideType;
    public bool HasEnableParameter => enableMember != null;

    public void Resolve()
    {
        if (resolved) return;
        resolved = true;
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (!assembly.GetName().Name.StartsWith("Unity.RenderPipelines", StringComparison.Ordinal)) continue;
            foreach (Type type in Types(assembly))
            {
                if (type.IsAbstract || type.Name.IndexOf(Marker, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (featureType == null && typeof(ScriptableRendererFeature).IsAssignableFrom(type)) featureType = type;
                else if (overrideType == null && typeof(VolumeComponent).IsAssignableFrom(type)) overrideType = type;
            }
        }
        if (overrideType != null) enableMember = FindEnable(overrideType);
    }

    // The feature must be in the renderer the pipeline asset renders with. A missing asset or renderer reads as absent.
    public bool FeaturePresent(UniversalRenderPipelineAsset asset)
    {
        if (featureType == null || asset == null) return false;
        ScriptableRenderer renderer = asset.scriptableRenderer;
        if (renderer == null) return false;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        for (Type type = renderer.GetType(); type != null; type = type.BaseType)
        {
            object list = type.GetProperty("rendererFeatures", flags | BindingFlags.DeclaredOnly)?.GetValue(renderer) ??
                type.GetField("rendererFeatures", flags | BindingFlags.DeclaredOnly)?.GetValue(renderer);
            if (list is not System.Collections.IEnumerable features) continue;
            foreach (object feature in features)
                if (feature != null && featureType.IsInstanceOfType(feature) && ((ScriptableRendererFeature)feature).isActive) return true;
            return false;
        }
        return false;
    }

    public bool OverrideUsable => overrideType != null && enableMember != null;

    public VolumeComponent Add(VolumeProfile profile)
    {
        if (!OverrideUsable) return null;
        return profile.Has(overrideType) ? profile.components.Find(c => c != null && c.GetType() == overrideType) : profile.Add(overrideType, false);
    }

    // Disabling the enable parameter is what stops the cache. Zero intensity can leave it running.
    public bool SetEnabled(VolumeComponent component, bool on)
    {
        if (component == null || enableMember == null) return false;
        object value = enableMember is FieldInfo f ? f.GetValue(component) : ((PropertyInfo)enableMember).GetValue(component);
        if (value is not VolumeParameter<bool> parameter) return false;
        parameter.overrideState = true;
        parameter.value = on;
        component.active = on;
        return true;
    }

    public void Remove(VolumeProfile profile)
    {
        if (profile != null && overrideType != null && profile.Has(overrideType)) profile.Remove(overrideType);
    }

    public string Describe() =>
        $"feature {featureType?.Name ?? "-"}, override {overrideType?.Name ?? "-"}, enable {enableMember?.Name ?? "-"}, " +
        $"compute {SystemInfo.supportsComputeShaders}, raytracing {SystemInfo.supportsRayTracing}, device {SystemInfo.graphicsDeviceType}";

    private static MemberInfo FindEnable(Type type)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public;
        foreach (FieldInfo field in type.GetFields(flags))
            if (typeof(VolumeParameter<bool>).IsAssignableFrom(field.FieldType) && Array.IndexOf(EnableNames, field.Name.ToLowerInvariant()) >= 0) return field;
        foreach (PropertyInfo property in type.GetProperties(flags))
            if (property.CanRead && typeof(VolumeParameter<bool>).IsAssignableFrom(property.PropertyType) && Array.IndexOf(EnableNames, property.Name.ToLowerInvariant()) >= 0) return property;
        return null;
    }

    private static IEnumerable<Type> Types(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e) { return Array.FindAll(e.Types, t => t != null); }
    }
}
