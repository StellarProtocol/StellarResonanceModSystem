using System;
using Stellar.Abstractions.Services;
using UnityEngine;
using UnityEngine.UI;

namespace Stellar.Infrastructure.Game;

// LiveBoxElement (fw 2.38.0): a fixed-size LAYOUT + BATCH boundary for hot content (a playback time, a seek slider).
// Measured 12-02 (Photo Studio Motion Studio, one 5 Hz UI clock changing a "m:ss" label, a Slider and three texts): each
// change cost a whole-window layout + re-batch — canvasRebuild avg 1.6-1.9 ms, max 12-16 ms while playing vs avg 1.35 /
// max ~2 ms stopped, and `[UiPerf.Queues] top uiLayout` = the window root.
//
// Structure: Slot "LiveBox" → Box "LiveBox:<name>" → "Content" → the element's child.
//  • SLOT: a LayoutElement with FIXED min = preferred size (LiveBoxRules.Axis), no layout group. Its parent's layout reads
//    only these constants. uGUI's PerformLayoutCalculation descends a rect only while it holds an ILayoutElement or an
//    ILayoutGroup, and PerformLayoutControl only while it holds an ILayoutController — the Box below holds neither, so a
//    window re-layout never even descends into the box.
//  • BOX: anchored in the slot at the fixed size (left edge, centred vertically; a <= 0 axis stretches), so in a
//    force-expanding Column a fixed width stays fixed. NO layout component: LayoutRebuilder.MarkLayoutForRebuild climbs
//    from a changed element only while each parent holds an active ILayoutGroup, so every change inside stops at Content
//    (the layout root = Content), never the window. It also carries the nested Canvas (batching boundary — overrideSorting
//    false, inherits sorting / pixelPerfect, same recipe as WindowBuilder.LiveCanvas.cs), a RectMask2D (Clip; a parent
//    RectMask2D still clips across an overrideSorting=false canvas, validated 11-09 for the sheen) and, only when the
//    content has EventSystem widgets, a GraphicRaycaster (the parent raycaster only tests graphics of ITS canvas).
//  • CONTENT: a stretched VLG (width forced to the box, child centred vertically at its preferred height).
// The framework's own forced re-layouts were checked so each stops at the box (WindowBuilder-Patterns.md "LiveBoxElement"):
// a structural change (Conditional flip / list count) of a binding built inside a box marks only that box (GatedBinding.Box
// → WindowToken.Note); a box is a bubble boundary (content inside never marks an enclosing bubble — LiveBoxRules.
// BubbleMayClaim), and a bubble INSIDE a box re-measures only its child and its pinned width climbs only to Content; the
// TMP ellipsis RelayoutForNewString stops at the first group with no group above it (= Content); the window's mount /
// re-skin forced rebuild doesn't reach the box (no controller on the slot), so those re-lay-out every box explicitly.
//
// Not inside a KeepAlive branch: the box stays a layout boundary but gets no Canvas (a parked tab hides by disabling its
// own Canvas — same rule as AddLiveCanvas). A soft park switches box canvases off with the window's own (.SoftPark.cs).
// Drag-reorder / drag-slot ghosts of content inside a box are parented to the box canvas (clipped to the box): keep lists
// and drag grids out of boxes.
internal sealed partial class WindowBuilder
{
    private LiveBoxGate? _liveBox;   // innermost live box being built (BuildScope.Box)

    private void BuildLiveBox(LiveBoxElement box, Transform parent, WindowToken token)
    {
        var host = NewLiveBoxHost(box, parent, token);
        var prevBox = _liveBox; var prevOwner = _bubbleOwner;
        _liveBox = host.Gate;
        _bubbleOwner = null;   // a box is a bubble boundary: its fixed size never changes an enclosing bubble's width
        var marks = GatedMarks(token);
        try { BuildElement(box.Child, host.Content, token); }
        finally { _liveBox = prevBox; _bubbleOwner = prevOwner; }
        TagBox(token, marks, host.Gate);   // also checks whether the content needs its own raycaster (ContentAdded)
    }

    private LiveBoxHost NewLiveBoxHost(LiveBoxElement box, Transform parent, WindowToken token)
    {
        var slot = UGuiPrimitives.NewChild("LiveBox", parent);
        var le = slot.AddComponent<LayoutElement>();
        var w = LiveBoxRules.Axis(box.Width); var h = LiveBoxRules.Axis(box.Height);
        le.minWidth = w.Min; le.preferredWidth = w.Preferred; le.flexibleWidth = w.Flexible;
        le.minHeight = h.Min; le.preferredHeight = h.Preferred; le.flexibleHeight = h.Flexible;
        var boxGo = UGuiPrimitives.NewChild(LiveBoxRules.Label(token.WindowId, box.Name, token.LiveBoxes.Count), slot.transform);
        PlaceBox(boxGo.GetComponent<RectTransform>(), box.Width, box.Height);
        if (box.Clip) boxGo.AddComponent<RectMask2D>();
        // Batching boundary only (overrideSorting stays false — see WindowBuilder.LiveCanvas.cs). Inside a KeepAlive branch:
        // none (that branch parks by disabling its own Canvas and expects nothing under it to draw).
        var canvas = _alive == null ? boxGo.AddComponent<Canvas>() : null;
        var content = UGuiPrimitives.NewChild("Content", boxGo.transform).GetComponent<RectTransform>();
        content.anchorMin = Vector2.zero; content.anchorMax = Vector2.one; content.offsetMin = Vector2.zero; content.offsetMax = Vector2.zero;
        var vlg = content.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(0, 0, 0, 0); vlg.spacing = 0f;
        vlg.childControlWidth = true; vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true; vlg.childForceExpandHeight = false;
        vlg.childAlignment = TextAnchor.MiddleLeft;
        var host = new LiveBoxHost { Gate = new LiveBoxGate(), Box = boxGo, Content = content, Canvas = canvas };
        host.Gate.ContentAdded = host.EnsureRaycaster;   // a lazy branch built into the box later may bring a widget
        token.LiveBoxes.Add(host);
        return host;
    }

    // Per axis: a fixed size anchors at the slot's left / vertical centre at that size; <= 0 stretches over the slot.
    private static void PlaceBox(RectTransform rt, float width, float height)
    {
        var fixW = width > 0f; var fixH = height > 0f;
        rt.anchorMin = new Vector2(0f, fixH ? 0.5f : 0f);
        rt.anchorMax = new Vector2(fixW ? 0f : 1f, fixH ? 0.5f : 1f);
        rt.pivot = new Vector2(0f, 0.5f);
        rt.sizeDelta = new Vector2(fixW ? width : 0f, fixH ? height : 0f);
        rt.anchoredPosition = Vector2.zero;
    }

    // The token's per-apply binding-list counts now (bindings past them are built afterwards) — every GatedLists entry.
    private static int[] GatedMarks(WindowToken t)
    {
        var m = new int[GatedLists.Length];
        for (var i = 0; i < m.Length; i++) m[i] = GatedLists[i](t).Count;
        return m;
    }

    // Tag every binding added since the marks with the box. Innermost wins (??=): a nested box tags its own range first.
    private static void TagBox(WindowToken t, int[]? marks, LiveBoxGate? box)
    {
        if (marks == null || box == null) return;
        for (var i = 0; i < marks.Length; i++)
        {
            var list = GatedLists[i](t);
            for (var k = marks[i]; k < list.Count; k++) if (list[k] is GatedBinding b) b.Box ??= box;
        }
        box.ContentAdded?.Invoke();
    }

    /// <summary>One LiveBoxElement's GameObjects (WindowToken.LiveBoxes).</summary>
    internal sealed class LiveBoxHost
    {
        public LiveBoxGate Gate = null!;
        public GameObject Box = null!;
        public RectTransform Content = null!;
        public Canvas? Canvas;                // null inside a KeepAlive branch
        public GraphicRaycaster? Raycaster;   // added once the content has an EventSystem widget

        // Buttons, toggles, sliders, input fields (Selectable) and scroll views (ScrollRect) are EventSystem-driven: under
        // the box's own canvas they need its own raycaster. Display-only boxes skip it (a raycaster is a per-frame
        // EventSystem cost). Checked after the build and after every lazy build into the box (LiveBoxGate.ContentAdded).
        public void EnsureRaycaster()
        {
            if (Raycaster != null || Canvas == null || Box == null) return;
            if (Box.GetComponentInChildren<Selectable>(true) == null && Box.GetComponentInChildren<ScrollRect>(true) == null) return;
            Raycaster = Box.AddComponent<GraphicRaycaster>();
        }

        /// <summary>Soft park: the box canvas follows the window's own canvas (WindowRenderer.SetOwnCanvases).</summary>
        public void SetCanvasEnabled(bool on)
        {
            if (Canvas != null && Canvas.enabled != on) Canvas.enabled = on;
            if (Raycaster != null && Raycaster.enabled != on) Raycaster.enabled = on;
        }
    }

    public sealed partial class WindowToken
    {
        internal readonly System.Collections.Generic.List<LiveBoxHost> LiveBoxes = new();   // LiveBoxElement boundaries
        private bool _boxStructural;   // a binding inside a box had a structural change this apply (→ RelayoutPendingBoxes)

        // A structural change inside a box: re-lay-out only that box's content (its own layout root), never the window.
        private void RelayoutPendingBoxes()
        {
            for (var i = 0; i < LiveBoxes.Count; i++)
            {
                var b = LiveBoxes[i];
                if (!b.Gate.StructuralPending) continue;
                b.Gate.StructuralPending = false;
                if (b.Content == null) continue;
                try { LayoutRebuilder.MarkLayoutForRebuild(b.Content); } catch { /* a destroyed box: skip */ }
                UiPerfStats.Count(UiCounter.BoxStructural);
            }
        }

        // Mount / re-skin: the window's forced rebuild stops at each box (no layout controller on its slot), so lay out
        // every box now too — the first paint is sized, and a font-scale change re-wraps box content the same frame.
        private void RelayoutAllBoxes()
        {
            for (var i = 0; i < LiveBoxes.Count; i++)
            {
                var c = LiveBoxes[i].Content;
                if (c == null || !c.gameObject.activeInHierarchy) continue;
                try { LayoutRebuilder.ForceRebuildLayoutImmediate(c); } catch { /* a destroyed box: skip */ }
            }
        }

        /// <summary>Soft park / unpark: every box canvas follows the window's own (WindowRenderer.SoftPark.cs).</summary>
        internal void SetLiveBoxCanvases(bool on)
        {
            for (var i = 0; i < LiveBoxes.Count; i++) LiveBoxes[i].SetCanvasEnabled(on);
        }
    }
}
