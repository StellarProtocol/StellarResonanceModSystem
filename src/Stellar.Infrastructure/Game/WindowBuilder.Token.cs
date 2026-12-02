using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Stellar.Infrastructure.Game;

// The WindowToken captured at build time + its per-tick Apply/Reskin passes. Split out of WindowBuilder.cs for
// the file-size gate; it is the same partial class, so the nested binding types (TextBinding, BarBinding, …,
// in WindowBuilder.Bindings*.cs) resolve without qualification.
internal sealed partial class WindowBuilder
{
    // ---- token + bindings (captured at build; Apply re-pulls dynamic leaves) ----

    public sealed partial class WindowToken   // KeepAlive branches: WindowBuilder.KeepAlive.cs
    {
        public GameObject Root = null!;
        public RectTransform Rect = null!;
        public bool Resizable;   // window's root is fixed-size (grip-resizable) rather than content-height-fit
        internal bool EditModeInteractive;   // window's controls stay clickable during layout-edit mode (toolbar only)
        internal bool EditHidden;   // layout-editor "Hide others" (transient) — beats the edit-mode force-show (WindowRenderer.EditHide.cs)
        // Stacking inputs. The rule itself is Stellar.Application.Services.WindowStacking (non-sticky, unit-tested).
        internal int ZOrder;     // plugin-set explicit draw order (higher = on top)
        internal Stellar.Abstractions.Domain.WindowCategory ZCat;   // HUD = lower layer; Tools/Debug = normal layer
        internal bool ZPopup;    // click-away popup → always stacked above everything else
        internal bool ZTopmost;  // WindowSpec.Topmost / IWindowTopmost.SetTopmost → above every non-topmost window
        internal bool ZLifted;   // HUD window explicitly fronted → normal layer until hidden (Park clears it)
        internal int ZAct;       // global activation counter at the LAST activation (mount, real show, front): newer on top
        internal Stellar.Application.Services.WindowStackKey StackKey => new(ZPopup, ZTopmost, ZOrder, ZCat, ZLifted, ZAct);
        private bool _laidOut;   // first structural layout done? (mount = immediate; later per-tick = deferred)

        /// <summary>Re-arm the immediate first-layout path when a hidden window is re-shown, so a content-sized popup
        /// sizes the same frame it reappears instead of one frame at its previous size (deferred rebuild path).</summary>
        internal void ResetLayout() => _laidOut = false;

        // ---- content-driven minimum width (RowElement.ConstrainsWindowMinWidth; enforced by WindowRenderer.ContentMinWidth.cs) ----
        internal string WindowId = "";
        internal float SpecMinWidth, SpecMaxWidth;   // WindowSpec.MinWidth / MaxWidth (canvas units)
        internal float EffectiveMinWidth;            // max(spec min, widest marked row's requirement), capped at max
        internal readonly List<RectTransform> WidthRows = new();   // the marked rows' HLG rects (BuildRow)
        // Re-measure every Nth apply (~0.5 s at the 10 Hz apply) as the catch-all for a preferred-width change that
        // isn't structural (a language switch re-pulls label text → uGUI re-lays-out on the next render). A
        // structural change / reskin pulls the next measure forward (see MarkMinWidthDue).
        private const int MinWidthPollEvery = 5;
        private const float MinWidthShrinkHysteresis = 6f;   // canvas units; see MeasureMinWidth
        private int _minWidthDue = MinWidthPollEvery;

        // Measure on the apply AFTER this one: a structural change only MARKS the layout dirty (deferred to the next
        // render), so measuring in the same apply would read the previous layout's cached preferred widths.
        private void MarkMinWidthDue() { if (_minWidthDue > 2) _minWidthDue = 2; }

        /// <summary>Recompute <see cref="EffectiveMinWidth"/> from the marked rows when due (or when
        /// <paramref name="force"/> — the mount, right after the forced first layout). Per row:
        /// <c>required = windowWidth + (row preferred width − row laid-out width)</c> — the delta carries every bit of
        /// window/column/padding chrome without hardcoding it. Reads only uGUI's CACHED layout values (no rebuild, so
        /// measuring never changes layout) and allocates nothing. Hidden rows (inactive in hierarchy — e.g. in a
        /// closed Conditional) are skipped. Stable under widening: growing the window grows the row's laid-out width
        /// by the same amount while its preferred width is unchanged, so the requirement doesn't move (no loop).
        /// Returns true when the effective minimum changed (by ≥ 0.5 unit).</summary>
        internal bool MeasureMinWidth(bool force)
        {
            if (WidthRows.Count == 0 || Rect == null) return false;
            if (!force && --_minWidthDue > 0) return false;
            _minWidthDue = MinWidthPollEvery;
            var windowW = Rect.rect.width;
            var required = 0f;
            for (var i = 0; i < WidthRows.Count; i++)
            {
                var row = WidthRows[i];
                if (row == null || !row.gameObject.activeInHierarchy) continue;
                var pref = LayoutUtility.GetPreferredWidth(row);
                if (pref <= 0f) continue;   // not laid out yet
                required = Mathf.Max(required, windowW + (pref - row.rect.width));
            }
            var eff = Mathf.Min(Mathf.Max(SpecMinWidth, Mathf.Ceil(required)), SpecMaxWidth);
            if (Mathf.Abs(eff - EffectiveMinWidth) < 0.5f) return false;
            // Shrink hysteresis: a GROWTH applies at once (the content needs the room), but a drop of only a few units is
            // ignored — the requirement can flip between two nearby values (ChatTools logged 621↔625 every few polls), and
            // a minimum held a few units high only raises the grip floor a little. A real shrink (font scale down, language
            // switch) clears it easily. Mount (force) always takes the measured value.
            if (!force && eff < EffectiveMinWidth && EffectiveMinWidth - eff < MinWidthShrinkHysteresis) return false;
            EffectiveMinWidth = eff;
            return true;
        }
        internal readonly List<TextBinding> Texts = new();
        internal readonly List<StyledTextBinding> StyledTexts = new();   // TMP real-bold emphasis headers
        internal readonly List<ButtonBinding> Buttons = new();
        internal readonly List<ToggleBinding> Toggles = new();
        internal readonly List<SliderBinding> Sliders = new();
        internal readonly List<XYPadBinding> XYPads = new();   // .XYPad.cs: dot follows Get, enabled dim, square fill
        internal readonly List<UGuiTextInput> Fields = new();
        // First InputElement built with AutoFocus=true (BuildInput records it, "first built wins"). The framework
        // focuses it on the window's USER-initiated show (WindowService arms it on the rising edge of Visible;
        // IWindowAutoFocus.TryFocusAutoField focuses it once its GameObject is active). Null = no AutoFocus field.
        internal UGuiTextInput? AutoFocusField;
        internal readonly List<FieldBinding> FieldSyncs = new();   // re-sync field text from Get() on external change
        internal readonly List<CondBinding> Conds = new();
        internal readonly List<LayerBinding> Layers = new();   // LayerStackElement overlay show/hide + fill (.LayerStack.cs)
        // ConditionalElement.Prebuild background build of hidden branches (null = none / done; WindowBuilder.Prebuild.cs).
        // ApplyCount/LastApplyFrame let it wait for an apply to fill a staged branch's texts before putting it away.
        internal PrebuildState? Prebuild;
        internal int ApplyCount, LastApplyFrame = -1;
        // The last Apply changed which branches/rows show in the visible window (Conditional flip, list / virtual-list count
        // change) → content may now sit under a still pointer: the renderer marks the ticker's hover pass dirty.
        internal bool MovedUnderPointer;
        internal readonly List<ListBinding> Lists = new();
        // Holds both the uniform VirtualListBinding and the measured VariableListBinding (WindowBuilder.VariableList.cs)
        // behind IVirtualListBinding — Apply() runs them FIRST (see Apply below) so slot Funcs resolve the fresh window.
        internal readonly List<IVirtualListBinding> VirtualLists = new();
        internal readonly List<SpriteBinding> Sprites = new();   // dynamic atlas sub-rect (SpriteElement.UvFunc)
        internal readonly List<IconBinding> Icons = new();       // live tile icon: re-pull bytes, swap texture on change
        internal readonly List<SwatchBinding> Swatches = new();
        internal readonly List<BarBinding> Bars = new();
        internal readonly List<ColorPickerBinding> Pickers = new();
        internal readonly List<FrameOpacityBinding> FrameOpacities = new();
        internal ContentOpacityBinding? ContentOpacity;   // WindowSpec.ContentOpacity (window-level, never in a KeepAlive branch)
        internal readonly List<HoverBinding> Hovers = new();           // per-apply pin-state poll (visual hover is ticker-driven)
        internal readonly List<SelectableBinding> Selectables = new(); // per-apply selected-state re-tint for SelectableElement rows
        internal readonly List<BubbleBinding> Bubbles = new();          // per-apply width solve (content-hug up to cap) for BubbleElement
        internal readonly List<MeterRowBinding> MeterRows = new();      // per-apply poll for bespoke CombatMeter rows
        internal readonly List<AccentRowBinding> AccentRows = new();    // per-apply poll for role-stripe/share-backdrop rows
        internal readonly List<GameTextureBinding> GameTextures = new();   // per-apply poll for GameTextureElement (sync with VirtualList)
        internal readonly List<CooldownTileBinding> CooldownTiles = new(); // per-apply poll for CooldownBar tiles (icon+fill+seconds+★)
        internal readonly List<ChartBinding> Charts = new();            // per-apply poll: re-mesh LineChart only on series/range change
        internal readonly List<Texture2D> IconTextures = new();        // PNG icons (HideAndDontSave) — reclaimed on destroy
        // Texture dedup for EVERY icon leaf (tiles, button chips, images, sprites, brand logo, pin stars):
        // leaves sharing one PNG byte[] reuse a single uploaded texture (keyed by array reference — plugins
        // hand back stable arrays). Populated and read in ONE place, WindowBuilder.LoadIcon. The texture is
        // owned by IconTextures (added once on first load), so disposal stays single — this map only prevents
        // the duplicate decode+upload, it does NOT own the texture.
        internal readonly Dictionary<byte[], Texture2D> AtlasCache = new();
        internal readonly List<Action<float>> Pulses = new();          // per-frame brand-logo glow pulse (ticker-driven)
        // Re-skin closures captured at build: each re-applies a themed sprite/colour/size from the (rebaked)
        // assets to its existing graphic. Run on a theme change instead of destroying+rebuilding the canvas
        // (which flickered) — uGUI is retained-mode, so in-place re-application is what avoids the 1-frame gap.
        internal readonly List<Action> ReskinActions = new();

        /// <summary>Re-apply the rebaked theme (sprites/colours/sizes) in place, then re-pull values. No GO
        /// destruction → flicker-free live theme switch.</summary>
        public void Reskin()
        {
            for (var i = 0; i < ReskinActions.Count; i++)
            {
                try { ReskinActions[i](); } catch { /* skip a bad leaf; never break the whole re-skin */ }
            }
            // A theme / font-scale change can move every bubble's natural width without any text changing, and bubbles
            // otherwise re-measure only on a content change (BubbleBinding.MarkDirty) — so re-measure them all once.
            for (var i = 0; i < Bubbles.Count; i++) Bubbles[i].MarkDirty();
            Apply();
            // Text sizes (Font Scale) change preferred sizes, but a re-skin doesn't auto-rebuild the layout —
            // rows could collapse (the "all sliders vanish after a font-scale drag; a tab switch brings them
            // back" bug — the tab switch was forcing this rebuild). Force it now.
            if (Rect != null) try { LayoutRebuilder.ForceRebuildLayoutImmediate(Rect); } catch { }
            RelayoutKeepAlives();   // a kept-alive branch is its own layout root — the window rebuild above stops at it
            RelayoutAllBoxes();     // so is every live box (.LiveBox.cs)
            _minWidthDue = 1;   // layout is current NOW (forced) → a font-scale/theme growth is measured next apply
        }

        public void Apply()
        {
            // VirtualLists FIRST: each sets its plugin's window-offset via OnWindow(first) and repositions/
            // activates its pooled rows. Must precede Conds + Texts so slot Funcs (which index snapshot[first+i])
            // and the polymorphic header/picker Conditionals inside each slot read the fresh offset this poll.
            ApplyCount++; LastApplyFrame = Time.frameCount;
            if (KeepAlives.Count > 0) TickKeepAliveRefresh();   // a parked branch whose data changed refreshes in the background
            // Every binding built inside a parked KeepAlive branch is skipped (GatedBinding.Runs; null gate = always runs).
            var structuralChange = false;
            _bgStructural = false; _boxStructural = false; _boxMoved = false;
            for (var i = 0; i < VirtualLists.Count; i++) if (GatedBinding.Runs(VirtualLists[i] as GatedBinding)) Note(ref structuralChange, VirtualLists[i] as GatedBinding, VirtualLists[i].Apply());
            // Visibility (Conds/Lists) next so SetActive is settled before value pulls — matches HudElementBuilder.
            // A SetActive that changes which branch/rows are shown also changes the content's preferred size, but
            // uGUI does NOT auto-rebuild a ContentSizeFitter-sized window on a descendant SetActive — so a
            // content-sized window (AutoSizeWidth launcher: Full↔Minimal↔horizontal) would keep its old size and
            // clip/overflow. Force one rebuild when any visibility changed (mirrors Reskin()).
            var vlBuilt = VirtualLists.Count;   // a Cond may lazily build a branch; apply any VirtualList it brought
            var flipped = false;   // a visible Conditional swapped branches (kept-alive tab flips aren't "structural")
            for (var i = 0; i < Conds.Count; i++)
            {
                if (!GatedBinding.Runs(Conds[i])) continue;
                Note(ref structuralChange, Conds[i], Conds[i].Apply());
                if (Conds[i].Flipped && !GatedBinding.InBackground(Conds[i])) flipped = true;
            }
            for (var i = vlBuilt; i < VirtualLists.Count; i++) if (GatedBinding.Runs(VirtualLists[i] as GatedBinding)) Note(ref structuralChange, VirtualLists[i] as GatedBinding, VirtualLists[i].Apply());
            for (var i = 0; i < Lists.Count; i++) if (GatedBinding.Runs(Lists[i])) Note(ref structuralChange, Lists[i], Lists[i].Apply());
            RelayoutBoundaries();
            MovedUnderPointer = (Layers.Count > 0 && ApplyLayers()) | structuralChange | flipped | _boxMoved;
            // Force the FIRST layout immediately even with no structural change: width-readback bindings (a
            // FillWidth LineChart reads its laid-out plot width) must see the resolved geometry on their first
            // poll, and a window with no Conditionals/Lists would otherwise leave _laidOut false and the rect
            // unsized until the next render frame. Later per-tick structural changes stay deferred (marked).
            if ((structuralChange || !_laidOut) && Rect != null)
            {
                // The FIRST structural layout (mount) is forced immediate so the window opens correctly sized.
                // Every later per-tick structural change (a Conditional flip / List-count change) only MARKS the
                // layout dirty — Unity coalesces it into its batched canvas rebuild on the next render. This turns
                // the synchronous whole-window ForceRebuild (the ~6ms ChatTools apply spike) into a deferred pass
                // off the Stellar tick. Nothing reads the window size synchronously after Apply (verified), so the
                // one-render-frame settle delay is imperceptible at the 10 Hz apply rate.
                try
                {
                    if (_laidOut) LayoutRebuilder.MarkLayoutForRebuild(Rect);
                    else { LayoutRebuilder.ForceRebuildLayoutImmediate(Rect); _laidOut = true; RelayoutAllBoxes(); }
                }
                catch { }
                MarkMinWidthDue();
                if (structuralChange) UiPerfStats.Count(UiCounter.Structural);   // [Hitch] ui:structural — whole-window rebuild marks
            }
            ApplyValues();
        }

        // A structural change inside a branch warming off screen (a nested Conditional's / list's first apply there) only
        // re-lays-out that branch: its KeepAlive host is a layout boundary, so the whole-window rebuild a visible change
        // gets would re-lay-out the visible tab for nothing (the `ui:structural` + 14-16 ms canvas rebuilds measured on
        // every background tab layout, 11-09).
        private bool _bgStructural;

        // LayerStack overlays: a show/hide changes what is under the pointer (→ hover rescan) but is never structural —
        // the layer sits under a non-layout host, so its SetActive re-lays-out only itself (.LayerStack.cs). Apply() calls it FIRST
        // in a non-short-circuit `|` (MovedUnderPointer), so overlays poll on every apply.
        private bool ApplyLayers()
        {
            var flipped = false;
            for (var i = 0; i < Layers.Count; i++)
                if (GatedBinding.Runs(Layers[i]) && Layers[i].Apply() && !GatedBinding.InBackground(Layers[i])) flipped = true;
            return flipped;
        }
        // Where a structural change re-lays-out (LiveBoxRules.Route): the window, a warming KeepAlive branch, or one live box.
        private void Note(ref bool structural, GatedBinding? b, bool changed)
        {
            if (!changed) return;
            var bg = GatedBinding.InBackground(b);
            switch (LiveBoxRules.Route(b?.Box != null, bg))
            {
                case StructuralScope.Box:
                    b!.Box!.StructuralPending = true; _boxStructural = true;
                    if (!bg) _boxMoved = true;   // still swaps what is under a still pointer → hover rescan
                    break;
                case StructuralScope.Background: _bgStructural = true; break;
                default: structural = true; break;
            }
        }
        private bool _boxMoved;   // a visible box had a structural change this apply (→ MovedUnderPointer)

        // Structural changes that stayed inside a layout boundary: re-lay-out just those boundaries, not the window.
        private void RelayoutBoundaries()
        {
            if (_bgStructural) RelayoutWarmingKeepAlives();   // warming KeepAlive branches (.KeepAlive.cs)
            if (_boxStructural) RelayoutPendingBoxes();       // live boxes (.LiveBox.cs)
        }

        /// <summary>Background (warming, off-screen) bubbles that still owed a width measure after the last apply
        /// (BubbleBinding's per-apply budget) — a prebuild reveal waits for 0 before it parks the branch.</summary>
        internal int BackgroundMeasurePending;

        private void ApplyValues()
        {
            BubbleBinding.BeginApplyBudget();
            ApplyLeafValues();
            BackgroundMeasurePending = BubbleBinding.BackgroundPending;
        }

        private void ApplyLeafValues()
        {
            for (var i = 0; i < Texts.Count; i++) if (GatedBinding.Runs(Texts[i])) Texts[i].Apply();
            for (var i = 0; i < StyledTexts.Count; i++) if (GatedBinding.Runs(StyledTexts[i])) StyledTexts[i].Apply();
            for (var i = 0; i < Sprites.Count; i++) if (GatedBinding.Runs(Sprites[i])) Sprites[i].Apply();
            for (var i = 0; i < Icons.Count; i++) if (GatedBinding.Runs(Icons[i])) Icons[i].Apply();
            for (var i = 0; i < GameTextures.Count; i++) if (GatedBinding.Runs(GameTextures[i])) GameTextures[i].Apply();
            for (var i = 0; i < Buttons.Count; i++) if (GatedBinding.Runs(Buttons[i])) Buttons[i].Apply();
            for (var i = 0; i < Toggles.Count; i++) if (GatedBinding.Runs(Toggles[i])) Toggles[i].Apply();
            for (var i = 0; i < Sliders.Count; i++) if (GatedBinding.Runs(Sliders[i])) Sliders[i].Apply();
            for (var i = 0; i < XYPads.Count; i++) if (GatedBinding.Runs(XYPads[i])) XYPads[i].Apply();
            for (var i = 0; i < Swatches.Count; i++) if (GatedBinding.Runs(Swatches[i])) Swatches[i].Apply();
            for (var i = 0; i < Bars.Count; i++) if (GatedBinding.Runs(Bars[i])) Bars[i].Apply();
            for (var i = 0; i < Pickers.Count; i++) if (GatedBinding.Runs(Pickers[i])) Pickers[i].Apply();
            for (var i = 0; i < FrameOpacities.Count; i++) if (GatedBinding.Runs(FrameOpacities[i])) FrameOpacities[i].Apply();
            ContentOpacity?.Apply();
            for (var i = 0; i < Hovers.Count; i++) if (GatedBinding.Runs(Hovers[i])) Hovers[i].Poll?.Invoke();
            for (var i = 0; i < Selectables.Count; i++) if (GatedBinding.Runs(Selectables[i])) Selectables[i].Apply();
            for (var i = 0; i < Bubbles.Count; i++) if (GatedBinding.Runs(Bubbles[i])) Bubbles[i].Apply();
            for (var i = 0; i < MeterRows.Count; i++) if (GatedBinding.Runs(MeterRows[i])) MeterRows[i].Apply();
            for (var i = 0; i < AccentRows.Count; i++) if (GatedBinding.Runs(AccentRows[i])) AccentRows[i].Apply();
            for (var i = 0; i < CooldownTiles.Count; i++) if (GatedBinding.Runs(CooldownTiles[i])) CooldownTiles[i].Apply();
            for (var i = 0; i < Charts.Count; i++) if (GatedBinding.Runs(Charts[i])) Charts[i].Apply();
            for (var i = 0; i < FieldSyncs.Count; i++) if (GatedBinding.Runs(FieldSyncs[i])) FieldSyncs[i].Apply();
        }

        /// <summary>Re-issue glyph UVs for every Text in the window after the dynamic font's atlas rebuilt.
        /// A shared OS dynamic font (WindowThemeAssets.MenuFont) repacks its atlas when a text-heavy panel
        /// requests many new glyphs; Text built earlier (incl. hidden tabs) keeps stale UVs → garbled glyphs
        /// until refreshed. uGUI auto-refreshes ENABLED tracked text, but hidden-tab text isn't — so we force
        /// ALL of them (GetComponentsInChildren(true) catches title/buttons/labels not in the binding lists).
        /// Only Text on the rebuilt font <paramref name="f"/> is touched — windows hold Text on more than one
        /// dynamic font (MenuFont, and ConfigureText's builtin for HudOverlay text), each with its OWN atlas.
        /// Returns how many Text were refreshed (diagnostic log).</summary>
        public int RefreshFontTexture(Font f)
        {
            if (Root == null) return 0;
            var texts = Root.GetComponentsInChildren<Text>(true);
            var n = 0;
            for (var i = 0; i < texts.Length; i++)
            {
                try { if (texts[i].font == f) { texts[i].FontTextureChanged(); n++; } } catch { }
            }
            return n;
        }

        /// <summary>Destroy native textures the GameObject teardown won't reclaim (the ColorPicker SV/hue
        /// bakes use HideFlags.HideAndDontSave). Call before destroying Root.</summary>
        public void DisposeNativeTextures()
        {
            for (var i = 0; i < Pickers.Count; i++) Pickers[i].Destroy();
            for (var i = 0; i < IconTextures.Count; i++) if (IconTextures[i] != null) UnityEngine.Object.Destroy(IconTextures[i]);
        }

        /// <summary>True while any of this window's text fields holds keyboard focus (drives the
        /// keyboard gate). Cheap; called per tick by WindowService via the renderer.</summary>
        public bool AnyFieldFocused
        {
            get { for (var i = 0; i < Fields.Count; i++) if (Fields[i].IsFocused) return true; return false; }
        }
    }

    // Binding inner-classes (Slider/Text/Button/Toggle/Swatch/Bar/FrameOpacity/Cond/List/Hover/Selectable)
    // live in the sibling partial WindowBuilder.Bindings.cs (split out for the file-size gate).
}
