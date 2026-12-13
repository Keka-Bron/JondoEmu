using System;
using System.Linq;
using System.Reflection;
using Il2CppCore.Rendering.Look;
using Il2CppCore.UILogic.EntityDisplay;
using UnityEngine.UIElements;

namespace Heroes;

// 3.8 displayers animate themselves; the old EntityDisplayerService no longer exists.
internal sealed class RenderingServices
{
    internal static RenderingServices Current { get; } = new();
    internal IntPtr Pointer { get; set; }
    private readonly System.Collections.Generic.Dictionary<IntPtr, VisualElement> components = new();
    internal void bdvx(VisualElement component) => components[component.Pointer] = component;
    internal void bdvy(VisualElement component) => components.Remove(component.Pointer);
    internal Il2CppSystem.Collections.Generic.List<VisualElement> bdvz()
    {
        var result = new Il2CppSystem.Collections.Generic.List<VisualElement>();
        foreach (var component in components.Values) result.Add(component);
        return result;
    }
}

internal static class ModernRendering
{
    // Verified against the December metadata: the registry has 91 entry types.
    // Scanning all interop types can fail on unrelated stripped generic types.
    internal static Type AddressableTypes => typeof(Il2Cpp.sf);

    internal static EntityLook ConvertLook(Il2Cpp.lrq protocol)
    {
        return Il2Cpp.ys.rxd(protocol);
    }

    internal static void Init(this AnimatedDisplayerComponent component, RenderingServices _, Il2Cpp.fum __) => component.Init();
    internal static void SetPause(this AnimatedDisplayerComponent component, bool paused) => component.m_isPaused = paused;
    internal static void SetLookAndDirection(AnimatedDisplayerComponent component, EntityLook look, Il2CppHelpers.Direction direction,
        int _, RenderingServices __, Il2Cpp.fum ___)
        => component.SetUp(look, Animation("AnimStatique", direction), false, true, false, false);
    internal static Il2Cpp.mow Animation(string name, Il2CppHelpers.Direction direction)
        => new(name, direction, true, false, true, false, default, default, false, new Il2CppSystem.Nullable<float>(), null, false);
    internal static void GenerateEntity(this AnimatedDisplayerComponent component, long _, EntityLook look, Il2Cpp.mow animation,
        bool hasMount, Il2CppHelpers.Direction __, string ___, bool hasAura, bool fullSize, bool outerShadow)
        => component.SetUp(look, animation, false, true, false, false);
}
