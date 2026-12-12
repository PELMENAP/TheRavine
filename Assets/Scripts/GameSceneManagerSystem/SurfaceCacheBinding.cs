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
    // The documented State parameter (Enabled or Disabled) is a bool or an enum; either spelling is accepted.
    private static readonly string[] EnableNames = { "state", "enable", "enabled", "isenabled" };
    private static readonly string[] OnNames = { "Enabled", "Enable", "On" };
    private static readonly string[] OffNames = { "Disabled", "Disable", "Off" };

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
    // Matching is by type name so the check needs no assembly scan and costs nothing on builds without the feature.
    public static bool FeaturePresent(UniversalRenderPipelineAsset asset)
    {
        if (asset == null) return false;
        ScriptableRenderer renderer = asset.scriptableRenderer;
        if (renderer == null) return false;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        for (Type type = renderer.GetType(); type != null; type = type.BaseType)
        {
            object list = type.GetProperty("rendererFeatures", flags | BindingFlags.DeclaredOnly)?.GetValue(renderer) ??
                type.GetField("rendererFeatures", flags | BindingFlags.DeclaredOnly)?.GetValue(renderer);
            if (list is not System.Collections.IEnumerable features) continue;
            foreach (object feature in features)
                if (feature is ScriptableRendererFeature f && f.isActive && f.GetType().Name.IndexOf(Marker, StringComparison.OrdinalIgnoreCase) >= 0) return true;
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

    // Disabling the State parameter is what stops the cache and drops its data. Zero intensity keeps it running.
    public bool SetEnabled(VolumeComponent component, bool on)
    {
        if (component == null || enableMember == null) return false;
        object parameter = enableMember is FieldInfo f ? f.GetValue(component) : ((PropertyInfo)enableMember).GetValue(component);
        if (parameter is not VolumeParameter volumeParameter) return false;
        PropertyInfo value = parameter.GetType().GetProperty("value", BindingFlags.Instance | BindingFlags.Public);
        if (value == null || !TryConvert(value.PropertyType, on, out object target)) return false;
        volumeParameter.overrideState = true;
        value.SetValue(parameter, target);
        component.active = on;
        return true;
    }

    // Removing the override leaves the component defaults in force, and the documented default State is Enabled.
    // Callers therefore keep a disabled override while the feature is in the renderer and remove it only when it is not.
    public void Remove(VolumeProfile profile)
    {
        if (profile == null || overrideType == null || !profile.Has(overrideType)) return;
        VolumeComponent component = profile.components.Find(c => c != null && c.GetType() == overrideType);
        profile.Remove(overrideType);
        if (component != null) UnityEngine.Object.Destroy(component);
    }

    public string Describe() =>
        $"feature {featureType?.Name ?? "-"}, override {overrideType?.Name ?? "-"}, state parameter {enableMember?.Name ?? "-"}, " +
        $"compute {SystemInfo.supportsComputeShaders}, raytracing {SystemInfo.supportsRayTracing}, device {SystemInfo.graphicsDeviceType}";

    private static MemberInfo FindEnable(Type type)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public;
        foreach (FieldInfo field in type.GetFields(flags))
            if (Array.IndexOf(EnableNames, field.Name.ToLowerInvariant()) >= 0 && Switchable(field.FieldType)) return field;
        foreach (PropertyInfo property in type.GetProperties(flags))
            if (property.CanRead && Array.IndexOf(EnableNames, property.Name.ToLowerInvariant()) >= 0 && Switchable(property.PropertyType)) return property;
        return null;
    }

    // A parameter qualifies when its value type is a bool or an enum that names both an on and an off state.
    private static bool Switchable(Type parameterType)
    {
        if (!typeof(VolumeParameter).IsAssignableFrom(parameterType)) return false;
        for (Type t = parameterType; t != null; t = t.BaseType)
        {
            if (!t.IsGenericType || t.GetGenericTypeDefinition() != typeof(VolumeParameter<>)) continue;
            Type value = t.GetGenericArguments()[0];
            return TryConvert(value, true, out _) && TryConvert(value, false, out _);
        }
        return false;
    }

    private static bool TryConvert(Type valueType, bool on, out object value)
    {
        value = null;
        if (valueType == typeof(bool))
        {
            value = on;
            return true;
        }
        if (!valueType.IsEnum) return false;
        foreach (string name in on ? OnNames : OffNames)
            foreach (string candidate in Enum.GetNames(valueType))
                if (string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = Enum.Parse(valueType, candidate);
                    return true;
                }
        return false;
    }

    private static IEnumerable<Type> Types(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e) { return Array.FindAll(e.Types, t => t != null); }
    }
}
