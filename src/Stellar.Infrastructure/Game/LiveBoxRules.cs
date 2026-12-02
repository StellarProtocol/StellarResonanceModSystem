namespace Stellar.Infrastructure.Game;

// The Unity-free half of LiveBoxElement (the GameObject side is WindowBuilder.LiveBox.cs): the box's layout sizes, where
// a structural change inside a box is re-laid-out, and which content bindings an enclosing bubble may claim. Pure, so the
// rules are unit-tested.

/// <summary>Where a structural change (a Conditional flip, a list / virtual-list count change) is re-laid-out.</summary>
internal enum StructuralScope
{
    /// <summary>The whole window (mark the window root for a layout rebuild) — the pre-2.38 behaviour for everything.</summary>
    Window,
    /// <summary>Inside a KeepAlive branch warming off screen: only that branch (WindowToken.RelayoutWarmingKeepAlives).</summary>
    Background,
    /// <summary>Inside a live box: only the box's content (the box's own size is fixed, so nothing outside can move).</summary>
    Box,
}

/// <summary>The layout values for one axis of a box's slot (a uGUI LayoutElement's min / preferred / flexible).</summary>
internal readonly struct BoxAxis
{
    public readonly float Min, Preferred, Flexible;
    public BoxAxis(float min, float preferred, float flexible) { Min = min; Preferred = preferred; Flexible = flexible; }
}

internal static class LiveBoxRules
{
    /// <summary>One axis of the box. A positive size is FIXED (min = preferred = size, never grows: flexible 0); 0 or less
    /// hands the axis to the parent (min/preferred 0, flexible 1). Never content-derived, which is what makes the box a
    /// layout boundary: its parent's layout never needs to ask what is inside it.</summary>
    public static BoxAxis Axis(float size) => size > 0f ? new BoxAxis(size, size, 0f) : new BoxAxis(0f, 0f, 1f);

    /// <summary>Where a structural change re-lays-out. The box is the innermost boundary: a box inside a warming KeepAlive
    /// branch still re-lays-out only itself.</summary>
    public static StructuralScope Route(bool inBox, bool inBackground)
        => inBox ? StructuralScope.Box : inBackground ? StructuralScope.Background : StructuralScope.Window;

    /// <summary>May the bubble whose own box is <paramref name="ownerBox"/> claim a content binding tagged with
    /// <paramref name="bindingBox"/>? Not when the binding sits in a box NESTED inside the bubble: the box's fixed size
    /// means its content can never change the bubble's width, so re-measuring the bubble on such a change is pure waste
    /// (each measure is a forced rebuild of the bubble's content, settled over three applies). A binding not tagged yet
    /// (null — its own box tags it later, after the bubble) is in the bubble's box or in none.</summary>
    public static bool BubbleMayClaim(LiveBoxGate? bindingBox, LiveBoxGate? ownerBox)
        => bindingBox == null || ReferenceEquals(bindingBox, ownerBox);

    /// <summary>The diagnostics name of a box: <c>LiveBox:&lt;name&gt;</c>, or <c>LiveBox:&lt;window&gt;.box&lt;n&gt;</c>
    /// when the element has none. It is the name of the box's GameObject, so a <c>[UiPerf.Queues] top uiLayout</c> path
    /// ending in <c>LiveBox:…/Content</c> is a layout pass that stopped at the box.</summary>
    public static string Label(string windowId, string? name, int index)
        => "LiveBox:" + (string.IsNullOrEmpty(name) ? windowId + ".box" + index : name);
}

/// <summary>One per live box, carried by every binding built inside it (GatedBinding.Box): a structural change of such a
/// binding sets <see cref="StructuralPending"/> and WindowToken.Apply re-lays-out only that box's content.</summary>
internal sealed class LiveBoxGate
{
    public bool StructuralPending;
    /// <summary>Something was built into the box after its first build (a lazy Conditional branch, a prebuild item): the
    /// box re-checks whether it now needs its own raycaster. Null in tests.</summary>
    public System.Action? ContentAdded;
}
