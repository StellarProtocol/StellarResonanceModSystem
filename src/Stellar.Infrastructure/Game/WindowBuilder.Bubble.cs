using Stellar.Abstractions.Services;
using UnityEngine;
using UnityEngine.UI;

namespace Stellar.Infrastructure.Game;

// BubbleElement rendering: a content-hugging, fill-tinted rounded "chat bubble" card. Kept in its own partial so
// WindowBuilder.cs / .Table.cs stay under the file-size gate. The width solve (hug-up-to-cap, then wrap) is done
// by a per-apply BubbleBinding (WindowBuilder.Bindings.Misc.cs); everything static is built here.
internal sealed partial class WindowBuilder
{
    // A rounded fill-tinted card that hugs its child's width. The child is hosted in a padded VLG that reports the
    // (wrapped) content's preferred HEIGHT up the chain; the parent layout group (always childControlHeight — see
    // the no-CSF note below) reads that and sizes the bubble's height to its content. The WIDTH is NOT driven by a
    // CSF — CSF.PreferredSize would use the child's UNWRAPPED width (never wrapping); instead BubbleBinding reads the
    // child's natural preferred width each apply and pins the bubble's LayoutElement to min(natural, cap), so the
    // bubble hugs a short child and fixes at the cap for a long one (its wrapping Text then flows to >1 line).
    //
    // Content-hug requires the parent layout to respect the child's width: a RowElement's HLG does
    // (childForceExpandWidth=false); a ColumnElement force-expands width, so a bubble dropped straight into a
    // Column fills the column instead of hugging (documented on BubbleElement — mirror the icon-in-a-Row gotcha).
    private void BuildBubble(BubbleElement bubble, Transform parent, WindowToken token)
    {
        var go = UGuiPrimitives.NewChild("Bubble", parent);

        // Width is binding-driven: flexibleWidth 0 so a Row HLG never stretches it, and min/preferredWidth set by
        // BubbleBinding. (Seeded once below so the first layout pass isn't a 0-width flash for a simple text child.)
        var le = go.AddComponent<LayoutElement>();
        le.flexibleWidth = 0f;

        var bg = AddBubbleBackground(go, bubble, token);

        // Padded child host. childForceExpandWidth so the (pinned-width) bubble stretches a wrapping Text child to
        // its inner width → the Text wraps; the VLG then reports that wrapped height up to the height-controlling
        // parent (see the no-CSF note below). Mirrors BuildSelectable's host, sans the Button and its CSF.
        var padX = Mathf.RoundToInt(bubble.PaddingX);
        var padY = Mathf.RoundToInt(bubble.PaddingY);
        var vlg = go.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(padX, padX, padY, padY); vlg.spacing = 0f;
        vlg.childControlWidth = true; vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true; vlg.childForceExpandHeight = false;
        vlg.childAlignment = TextAnchor.UpperLeft;
        // NO ContentSizeFitter here. Every BubbleElement is placed inside a framework container whose layout group
        // has childControlHeight = true (RowElement/ColumnElement, CellElement, the SelectableElement host, and the
        // variable-list slot) — that parent is ALREADY the bubble's HEIGHT authority: it reads the preferred height
        // this VLG reports up the chain and sizes the bubble to it. A vertical ContentSizeFitter here too would give
        // the height TWO controllers at once (the uGUI "a layout-group child must not also carry a CSF" anti-pattern);
        // sub-pixel rounding keeps the two from ever agreeing, so uGUI re-registers and REBUILDS every visible bubble
        // subtree on EVERY CanvasUpdate frame (independent of the framework's 10 Hz apply) — ~19 ms/frame, halving FPS
        // whenever a BubbleElement window (the ChatTools log) is open. Width was never CSF-driven (horizontalFit was
        // already Unconstrained — BubbleBinding's LayoutElement pins the hugged width), so the whole component goes.

        // The binding exists BEFORE the child is built so the child's content bindings — including ones a lazy
        // Conditional branch builds later (BuildScope carries _bubbleOwner) — can be tagged as this bubble's
        // (.BubbleOwner.cs): their changes are what trigger a width re-measure.
        var binding = new BubbleBinding
        {
            Le = le, Parent = parent as RectTransform,
            MaxWidth = bubble.MaxWidth, PadX = padX * 2f,   // total horizontal padding (both sides)
            NoCap = _widthRowDepth > 0,                      // inside a min-width row: hug natural (see BuildRow)
            Box = _liveBox,   // its own live box (null = none), set now: TagBubbleOwner below compares content against it
        };
        binding.Child = BuildOwnedChild(bubble.Child, go.transform, token, binding)!;
        if (binding.Child == null) binding.PendingHost = go.transform;   // sliced: the child is a later prebuild item
        // Per-refresh fill colour (BubbleElement.FillColorFn, mirroring BarElement.FillColorFn): attach the override
        // ONLY when set, so a bubble that leaves it null keeps the static fill painted above with no machinery.
        if (bubble.FillColorFn != null) { binding.FillGraphic = bg; binding.FillColorFn = bubble.FillColorFn; }
        if (bubble.OutlineColorFn != null) { binding.Outline = AddBubbleOutline(go, bubble); binding.OutlineColorFn = bubble.OutlineColorFn; }
        token.Bubbles.Add(binding);
        binding.Apply();        // seed the width (and the first fill-colour poll) before the window's first layout rebuild
    }

    // Build the bubble's single content child with `owner` as the current bubble (captured by any Conditional inside for
    // its lazy branch build), then claim every content binding the child added (.BubbleOwner.cs). Returns the child.
    // Inside a time-sliced prebuild (a bubble is a sliceable container, .Prebuild.cs) the child is only QUEUED, with
    // `owner` in its captured scope: each later item tags its own bindings (BuildStep) and the binding finds the child on
    // its first apply (BubbleBinding.PendingHost). A SettingsKit section panel is a bubble, so before this the whole
    // per-plugin rate panel (18 rows × 2 Pill dropdowns) was ONE atomic 32 ms item. Returns null when queued.
    private RectTransform? BuildOwnedChild(HudElement child, Transform host, WindowToken token, BubbleBinding owner)
    {
        var prevOwner = _bubbleOwner;
        _bubbleOwner = owner;
        if (_slicer != null)
        {
            try { BuildChild(child, host, token); }
            finally { _bubbleOwner = prevOwner; }
            return null;
        }
        var marks = new BindingMarks(token);
        var childIdx = host.childCount;            // the single content child BuildElement is about to add
        try { BuildElement(child, host, token); }
        finally { _bubbleOwner = prevOwner; }
        TagBubbleOwner(token, marks, owner);
        return childIdx < host.childCount ? host.GetChild(childIdx) as RectTransform : null;
    }

    // The rounded SLICED background (the same SwatchBg chip BuildSelectable uses, or a baked rounder sprite when
    // CornerRadius > 0), tinted to FillColor with its ALPHA kept so translucent bubbles work. raycastTarget=false
    // → the bubble is click-through-neutral (never eats clicks meant for a Selectable wrapping it, or behind it).
    // Null FillColor = a themed menu-accent default, re-tinted on a theme change so the four presets track.
    // Returns the background Image (the bubble's fill Graphic) so BuildBubble can hand it to the BubbleBinding
    // for a per-refresh FillColorFn re-tint (mirrors how BuildBarTrack returns the bar's fill Graphic).
    private Image AddBubbleBackground(GameObject go, BubbleElement bubble, WindowToken token)
    {
        var bg = go.AddComponent<Image>();
        var sprite = _assets.BubbleBg(Mathf.RoundToInt(bubble.CornerRadius));  // null in a pre-bake sandbox
        if (sprite != null) { bg.sprite = sprite; bg.type = Image.Type.Sliced; }
        bg.raycastTarget = false;
        var fill = bubble.FillColor;
        Color Tint() => fill is { } f
            ? new Color(f.R, f.G, f.B, f.A)
            : new Color(_assets.MenuAccent.r, _assets.MenuAccent.g, _assets.MenuAccent.b, 0.28f);
        bg.color = Tint();
        if (fill == null) token.ReskinActions.Add(() => { if (bg != null) bg.color = Tint(); });
        return bg;
    }

    // BubbleElement.OutlineColorFn: a 1-px (or OutlineWidth) rounded ring (same radius as the fill sprite) stretched over the bubble.
    // ignoreLayout → the VLG never measures it, so showing/hiding it can't change the bubble's size; added AFTER the
    // content child so BuildBubble's "single content child" index is unaffected; raycastTarget=false like the fill.
    // Starts disabled — BubbleBinding enables + tints it from the first OutlineColorFn poll.
    private Image AddBubbleOutline(GameObject go, BubbleElement bubble)
    {
        var ringGo = UGuiPrimitives.NewChild("Outline", go.transform);
        ringGo.AddComponent<LayoutElement>().ignoreLayout = true;
        var rt = ringGo.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
        var ring = ringGo.AddComponent<Image>();
        var radius = Mathf.RoundToInt(bubble.CornerRadius);
        // OutlineWidth 0 = the original 1-px ring sprite, untouched. > 0 = a thicker ring from the 2×-baked half-px
        // cache (theme-independent, baked once per (radius, width)), drawn at multiplier 2 so it lands at the same
        // corner radius as the fill and grows INWARD from the bubble edge.
        var thick = bubble.OutlineWidth > 0f;
        var sprite = thick ? _assets.BubbleOutlineWidth(radius, bubble.OutlineWidth) : _assets.BubbleOutline(radius);
        if (sprite != null)
        {
            ring.sprite = sprite; ring.type = Image.Type.Sliced;
            if (thick) ring.pixelsPerUnitMultiplier = 2f;
        }
        ring.raycastTarget = false;
        ring.enabled = false;
        return ring;
    }
}
