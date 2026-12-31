using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

public static class UiFocus
{
    private static readonly List<object> Owners = new();
    private static int dismissed = -1;
    public static event Action Changed;
    public static event Action DismissRequested;
    public static object ConsoleOwner { get; set; }
    public static bool CanOpenWindow(bool forced) => Free || forced && Owns(ConsoleOwner);

    public static bool ClaimEscape(object owner, int frame)
    {
        if (!Owns(owner) || dismissed == frame) return false;
        dismissed = frame;
        return true;
    }
    public static bool Free => Owners.Count == 0;
    public static bool Owns(object owner) => !Free && ReferenceEquals(Owners[^1], owner);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset()
    {
        Owners.Clear();
        dismissed = -1;
        ConsoleOwner = null;
        Changed = null;
        DismissRequested = null;
    }

    public static void RequestDismiss() => DismissRequested?.Invoke();

    public static void Set(object owner, bool visible)
    {
        if (visible)
        {
            if (Owners.Contains(owner)) return;
            Owners.Add(owner);
        }
        else if (!Owners.Remove(owner)) return;
        Changed?.Invoke();
    }

    public static VisualElement GameplayLayer(VisualElement parent)
    {
        var root = UiKit.Box(parent, "ui-layer");
        root.pickingMode = PickingMode.Ignore;
        root.style.position = Position.Absolute;
        root.style.left = root.style.right = root.style.top = root.style.bottom = 0;
        GameplayOnly(root);
        return root;
    }

    public static void GameplayOnly(VisualElement root)
    {
        void Refresh() => UiKit.Show(root, Free);
        void Attach()
        {
            Changed -= Refresh;
            Changed += Refresh;
            Refresh();
        }
        root.RegisterCallback<AttachToPanelEvent>(_ => Attach());
        root.RegisterCallback<DetachFromPanelEvent>(_ => Changed -= Refresh);
        if (root.panel != null) Attach();
    }
}
