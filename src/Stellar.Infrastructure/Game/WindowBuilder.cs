using System;
using Stellar.Abstractions.Diagnostics;
using System.Collections.Generic;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using UnityEngine;
using UnityEngine.UI;

namespace Stellar.Infrastructure.Game;

/// <summary>
/// Pure uGUI builder for an interactive window element tree — no IL2CPP / game deps, so it runs headlessly
/// in the UI sandbox as well as in-game. Builds the GlassMenu frosted chrome (sibling partial
/// <c>.Chrome.cs</c>) + the widgets (<c>.Widgets.cs</c>) from a <see cref="WindowRegistration"/> onto a
/// caller-supplied parent, captures dynamic leaves as bindings (re-applied by <see cref="WindowToken.Apply"/>),
/// and reuses <see cref="UGuiPrimitives"/> for layout/text plumbing (shared with HudElementBuilder).
/// Sibling to HudElementBuilder; the HUD path is untouched. Spacing follows the spec Measurement contract.
/// </summary>
internal sealed partial class WindowBuilder
{
    // Well-known id of the layout-editor toolbar window — the one window whose controls stay clickable while
    // layout-edit mode is active (every other window's controls are suppressed; see SuppressClickInEditMode).
    internal const string LayoutToolbarWindowId = "framework.layout-toolbar";
    /// <summary>The layout toolbar's "Reset all" confirm dialog — interactive in edit mode like the toolbar.</summary>
    internal const string LayoutResetDialogWindowId = "framework.layout-reset-confirm";

    private readonly WindowThemeAssets _assets;
    // HUD sprite/colour set for SurfaceStyle.HudOverlay windows (rounded pill/bar 9-slice + shadowed HudText),
    // baked + owned by WindowRenderer and re-baked in place on theme change. Null in the sandbox → the HudOverlay
    // branch falls back to white/black text so it still builds a tree (never hit by Menu windows). Set once by
    // the renderer (stable object reference; its sprites mutate on rebake, so no re-set needed).
    internal HudThemeAssets? HudAssets { get; set; }
    // The surface style of the window CURRENTLY being built — set at the top of Build() from spec.Surface, before
    // the recursive descent, so every nested Text/Bar/Pill leaf sees it. Menu (default) leaves every existing
    // window byte-identical; HudOverlay reroutes those three leaf types to the ported HUD renders (.HudOverlay.cs).
    private SurfaceStyle _surface = SurfaceStyle.Menu;
    // The variable-list SLOT whose pool element is being built (null outside one). Every Conditional built under it
    // captures it as CondBinding.Gate, so the first-build cap can keep an over-budget slot fully idle (.VariableList.cs).
    private GameObject? _condGate;
    // >0 while building INSIDE a RowElement.ConstrainsWindowMinWidth row: a BubbleElement built there hugs its natural
    // width instead of capping at its parent's width (BubbleBinding.NoCap) — see BuildRow (.Layout.cs) for why.
    private int _widthRowDepth;
    // Per-frame field-tick hook (cursor/Esc/debounce). Injected by the renderer (which owns a
    // MonoBehaviour ticker); null in the sandbox (static render needs no tick). Mirrors HudElementBuilder's
    // registerBar animator hook.
    private readonly Action<UGuiTextInput>? _registerField;
    // ColorPicker SV/hue drag hook: (area rect, pick(nx,ny)) → the renderer's interaction ticker polls it.
    // Null in the sandbox (static render).
    private readonly Action<RectTransform, Action<float, float>>? _registerDrag;
    // Window drag-to-move hook: (handle, window root, windowId, editOnly) → ticker moves the root on drag.
    // editOnly=true (overlay/status chromes) restricts the drag to layout edit-mode so they don't move during
    // play; windowId lets the ticker apply the layout editor's per-plugin edit filter to edit-only windows.
    private readonly Action<RectTransform, RectTransform, string, bool>? _registerWindowDrag;
    // Tile hover hook: (cell rect, setHover(bool)) → ticker polls the pointer against the cell + toggles the
    // hover visual (icon grow + icon/label brighten). Null in the sandbox → tiles render in their rest state.
    private readonly Action<RectTransform, Action<bool>>? _registerHover;
    // Per-frame pulse hook: the ticker calls the registered Action with a 0..1 pulse value (brand-logo glow).
    // Null in the sandbox → the logo renders static at the rest pulse.
    private readonly Action<Action<float>>? _registerPulse;

    // Window resize hook: (grip, window root, min size, max size, windowId, editOnly) → the ticker resizes the
    // root on grip drag. editOnly = the window's EditModeDragOnly flag: a pinned overlay resizes only in layout
    // edit-mode (mirrors the move gate); free-drag dialogs resize any time. windowId lets the ticker apply the
    // layout editor's per-plugin edit filter to edit-only grips.
    // A settable property (not a ctor param) to stay under the ctor-dependency cap; set by WindowRenderer.
    // Null in the sandbox → the grip renders but doesn't resize.
    internal Action<RectTransform, RectTransform, Vector2, Vector2, string, bool>? RegisterResize { get; set; }

    // Drag-to-rearrange hooks (CombatMeter raid grid). RegisterDragSlot: (cell rect, key, canDrag, setHover) →
    // the ticker drives the drag (ghost + hover highlight + drop). SetDragSlotDrop: (fromKey,toKey)→ wired once
    // per grid build. Settable properties (not ctor params) to stay under the ctor-dependency cap; set by
    // WindowRenderer. Null in the sandbox → cells render statically with no drag.
    internal Action<RectTransform, int, Func<bool>, Action<bool>>? RegisterDragSlot { get; set; }
    internal Action<Action<int, int>>? SetDragSlotDrop { get; set; }

    // Row right-click hook: (cell rect, callback) → the ticker fires the callback on right-button-down over the
    // cell. Used by the CombatMeter row context menu. Null in the sandbox → right-click is inert.
    internal Action<RectTransform, Action>? RegisterRightClick { get; set; }

    // Drag-reorder hook for ListElement.OnReorder: the ticker drives the press→threshold→drag→drop gesture over the
    // list's slots (ghost + insertion bar + scroll lock). ClickSuppressed: true while/just after a reorder drag, so
    // the Selectable click the EventSystem may deliver on the release is swallowed. Null in the sandbox → static.
    internal Action<ReorderListReg>? RegisterReorderList { get; set; }
    internal Func<bool>? ClickSuppressed { get; set; }

    // Render-texture host hook: (RawImage, boxed-texture supplier, drag cb, scroll cb, pan cb) → the ticker binds
    // the texture each frame and routes drag (orbit), scroll (zoom) and shift+drag (pan) over the box to the
    // callbacks. Used by the inspector 3D portrait. Null in the sandbox → the box stays blank.
    internal Action<RawImage, Func<object?>, Action<float, float>?, Action<float>?, Action<float, float>?, Action<int, int>?>? RegisterRenderHost { get; set; }

    // Game-asset icon hook: (RawImage, boxed-texture supplier, optional UV supplier, box W, box H) → the
    // ticker binds the texture (and atlas sub-rect) each frame, showing the image only once the async load
    // lands, and letterboxes the centred RawImage to the texel aspect within the box. Used by
    // GameTextureElement (profession crests / imagine icons). Null in the sandbox → the box stays blank.
    internal Action<RawImage, Func<object?>, Func<UvRect>?, float, float>? RegisterGameTexture { get; set; }

    // Scrollbar drag-exclusion hook: the interaction ticker skips window-drag starts over these rects so
    // the uGUI Scrollbar receives the press (whole-frame-draggable Party windows hijacked it otherwise).
    // Not scrollbar-only: any EventSystem drag control (Slider, chart zoom bar) registers here too.
    internal Action<RectTransform>? RegisterScrollbar { get; set; }

    // Scroll-view content-rect hook: the interaction ticker watches these content rects for per-frame motion so
    // SyncPixelPerfect can drop pixelPerfect while a list is being scrolled (same per-frame re-snap/rebatch cost
    // as a window drag — this is the chat-log scroll FPS fix). The ScrollRect itself lets the ticker stop a coasting
    // list on wheel / press (WindowInteractionTicker.ScrollInertia.cs). Null in the sandbox → a no-op.
    internal Action<RectTransform, ScrollRect>? RegisterScrollView { get; set; }

    // Slot-drag exclusion hook for a clickable meter-row voice icon: (cell rect, excluded) → the ticker
    // adds/removes it from VoiceClickRects so a press on the icon reaches its EventSystem Button (cycle voice)
    // instead of starting a raid-slot rearrange drag. The row binding calls it as the cell's clickability flips.
    internal Action<RectTransform, bool>? SetVoiceClickExcluded { get; set; }

    // Line-chart pan/zoom hook: (plot rect, getWindow, setWindow, total seconds, min span) → the ticker
    // zooms the visible window on scroll-over-plot (around the cursor's time) and pans it on left-drag, all
    // clamped via ChartWindow. Null in the sandbox → the plot renders statically (gestures verified in-game).
    internal Action<RectTransform, Func<(float, float)>, Action<(float, float)>, Func<float>, Func<float>>? RegisterChartPan { get; set; }

    // Line-chart navigator-brush hook: the ticker drives the brush window on drag. Args: the navigator plot
    // rect (cursor X → time over [0,total]), the left/right resize-handle rects + the body rect (hit-test
    // priority: handle = resize that edge, body = pan), then getWindow/setWindow/total/min-span. All window
    // math is ChartWindow. Null in the sandbox → the brush renders statically (no live drag; verified
    // in-game), so the navigator strip still shows the current range. Mirrors RegisterChartPan.
    internal ChartNavRegistrar? RegisterChartNav { get; set; }

    // Bundles the navigator-brush registration so the call site stays under the 5-param analyzer gate.
    internal sealed record ChartNavRegistrar(Action<ChartNavReg> Add)
    {
        internal void Invoke(ChartNavReg reg) => Add(reg);
    }

    // The navigator-brush registration payload (the ticker copies it into its ChartNav list).
    internal sealed class ChartNavReg
    {
        public RectTransform Nav = null!;          // navigator inner plot rect (full-range; cursor X → time)
        public RectTransform Left = null!;         // left resize handle
        public RectTransform Right = null!;        // right resize handle
        public RectTransform Body = null!;         // draggable middle (pan)
        public Func<(float, float)> Get = null!;
        public Action<(float, float)> Set = null!;
        public Func<float> Total = null!;
        public Func<float> MinSpan = null!;
    }

    public WindowBuilder(WindowThemeAssets assets,
        Action<UGuiTextInput>? registerField = null,
        Action<RectTransform, Action<float, float>>? registerDrag = null,
        Action<RectTransform, RectTransform, string, bool>? registerWindowDrag = null,
        Action<RectTransform, Action<bool>>? registerHover = null,
        Action<Action<float>>? registerPulse = null)
    {
        _assets = assets;
        _registerField = registerField;
        _registerDrag = registerDrag;
        _registerWindowDrag = registerWindowDrag;
        _registerHover = registerHover;
        _registerPulse = registerPulse;
    }

    /// <summary>Builds <paramref name="reg"/> under <paramref name="parent"/> and returns the token.
    /// <paramref name="firstApply"/> false = STRUCTURE only (WindowSpec.Prebuild at the login screen): the tree is built
    /// but no value is pulled — no text/visibility/list lambda runs and no Conditional branch is built; the token's first
    /// Apply does that later (WindowRenderer.MountStructure).</summary>
    public WindowToken Build(WindowRegistration reg, Transform parent, bool firstApply = true)
    {
        var token = new WindowToken();
        _surface = reg.Spec.Surface;   // per-window; read by BuildText/BuildBar/BuildPill for the HudOverlay branch
        token.Resizable = reg.Spec.Resizable;
        token.WindowId = reg.Spec.Id;
        token.SpecMinWidth = token.EffectiveMinWidth = reg.Spec.MinWidth; token.SpecMaxWidth = reg.Spec.MaxWidth;
        // Only the layout toolbar (and its Reset-all confirm dialog) stay interactive during edit mode (detected by
        // their well-known ids so the public WindowRegistration API stays unchanged — adding a ctor param would break
        // already-built plugins).
        token.EditModeInteractive = reg.Spec.Id is LayoutToolbarWindowId or LayoutResetDialogWindowId;
        var hitchT = HitchProbe.Begin();   // [Hitch] build-phase buckets (diagnostics only)
        var (root, content) = BuildChrome(reg, parent, token);
        token.Root = root.gameObject; token.Rect = root;
        hitchT = HitchProbe.Lap("build:chrome", hitchT);
        BuildElement(reg.Root, content, token);
        BindContentOpacity(reg.Spec, root, token);   // after the tree: groups go on the top-level content children
        hitchT = HitchProbe.Lap("build:tree", hitchT);
        if (!firstApply) { token.StructureOnly = true; return token; }
        token.Apply(); HitchProbe.End("build:firstApply", hitchT);   // first paint (builds the active Cond branches)
        return token;
    }

    // The WindowToken class (captured bindings + its per-tick Apply/Reskin passes) lives in the sibling partial
    // WindowBuilder.Token.cs (split out for the file-size gate). Its binding inner-classes
    // (Slider/Text/Button/Toggle/Swatch/Bar/FrameOpacity/Cond/List/Hover/Selectable) live in
    // WindowBuilder.Bindings.cs.

    // ---- recursive builder ----

    private void BuildElement(HudElement el, Transform parent, WindowToken token)
    {
        switch (el)
        {
            case RowElement r: BuildRow(r, parent, token); break;              // .Layout.cs
            case ColumnElement c: BuildColumn(c, parent, token); break;
            case PanelElement pn: BuildPanel(pn, parent, token); break;
            case BubbleElement bub: BuildBubble(bub, parent, token); break;    // .Bubble.cs
            case BackdropElement bd: BuildBackdrop(bd, parent, token); break;
            case TextElement t:   BuildText(t, parent, token); break;
            case SeparatorElement sep: BuildSeparator(parent, token, sep.Vertical); break;
            case SpacerElement sp: BuildSpacer(parent, sp.Width, sp.Height); break;
            case ButtonElement b:  BuildButton(b, parent, token); break;       // .Widgets.cs
            case ToggleElement tg: BuildToggle(tg, parent, token); break;      // .Widgets.cs
            case SliderElement sl: BuildSlider(sl, parent, token); break;      // .Widgets.cs
            case XYPadElement xy: BuildXYPad(xy, parent, token); break;        // .XYPad.cs
            case InputElement inp: BuildInput(inp, parent, token); break;      // .Widgets.cs
            case TextAreaElement ta: BuildTextArea(ta, parent, token); break;  // .Widgets.cs
            case DropdownElement dd: BuildDropdown(dd, parent, token); break;  // .Dropdown.cs
            case ComboBoxElement cbx: BuildComboBox(cbx, parent, token); break;  // .ComboBox.cs
            case ScrollElement sc: BuildScroll(sc, parent, token); break;      // .Widgets.cs
            case ColorPickerElement cp: BuildColorPicker(cp, parent, token); break; // .ColorPicker.cs
            case SwatchElement sw: BuildSwatch(sw, parent, token); break;       // .Preview.cs
            case PillElement p:    BuildPill(p, parent, token); break;          // .Preview.cs (Themes preview)
            case BarElement br:    BuildBar(br, parent, token); break;          // .Preview.cs (Themes preview)
            case ConditionalElement cond: BuildConditional(cond, parent, token); break;
            case LayerStackElement ls: BuildLayerStack(ls, parent, token); break;   // .LayerStack.cs
            case ConfirmHostElement ch: BuildConfirmHost(ch, parent, token); break; // .ConfirmHost.cs
            case LiveBoxElement lb: BuildLiveBox(lb, parent, token); break;         // .LiveBox.cs
            case ListElement list: BuildList(list, parent, token); break;
            case VirtualListElement vlist: BuildVirtualList(vlist, parent, token); break;
            case TileElement tile: BuildTile(tile, parent, token); break;       // .Tiles.cs
            case ImageElement img:  BuildImage(img, parent, token); break;       // .Tiles.cs
            case SlicedImageElement si: BuildSlicedImage(si, parent, token); break; // .SlicedImage.cs
            case SpriteElement sp:  BuildSprite(sp, parent, token); break;       // .Tiles.cs
            case BrandLogoElement bl: BuildBrandLogo(bl, parent, token); break;  // .Tiles.cs
            case CellElement cell:  BuildCell(cell, parent, token); break;        // .Table.cs
            case SelectableElement sel: BuildSelectable(sel, parent, token); break; // .Table.cs
            case MeterRowElement mr:                                               // .MeterRow.cs
                var mrT = HitchProbe.Begin(); BuildMeterRow(mr, parent, token); HitchProbe.End("build:meterRow", mrT); break;
            case AccentRowElement ar: BuildAccentRow(ar, parent, token); break;    // .MeterRow.cs
            case CooldownTileElement ct: BuildCooldownTile(ct, parent, token); break;  // .CooldownTile.cs
            case DragSlotElement ds: BuildDragSlot(ds, parent, token); break;      // .DragSlot.cs
            case RenderTextureHostElement rh: BuildRenderHost(rh, parent); break;  // .DragSlot.cs
            case GameTextureElement gt: BuildGameTexture(gt, parent, token); break; // .GameTexture.cs
            case LineChartElement lc: BuildLineChart(lc, parent, token); break;     // .LineChart.cs
        }
    }

    // Measurement contract: body padding 12, section gap 12, row gap 8, separator margin 2.
    private const float RowGap = 8f;
    private const float SectionGap = 12f;

    private void BuildLayout(IReadOnlyList<HudElement> children, Transform parent, WindowToken token, float gap, int columns)
    {
        var go = UGuiPrimitives.NewChild(columns == UGuiPrimitives.RowMode ? "Row" : columns > 1 ? "Grid" : "Column", parent);
        UGuiPrimitives.AddLayout(go, gap, columns);
        // Columns expand their children to the full window width (so Text wraps + Rows fill + Spacer pushes
        // to the real right edge). Rows stay content-sized (buttons size to their label). HUD-side
        // HudElementBuilder keeps the shared AddLayout default — this override is window-only.
        if (columns == UGuiPrimitives.ColumnMode && go.GetComponent<VerticalLayoutGroup>() is { } vlg)
            vlg.childForceExpandWidth = true;
        foreach (var child in children) BuildChild(child, go.transform, token);   // inline, or a prebuild item (.Prebuild.cs)
    }

    private void BuildColumn(ColumnElement c, Transform parent, WindowToken token)
    {
        BuildLayout(c.Children, parent, token, c.Gap == 0f ? SectionGap : c.Gap, UGuiPrimitives.ColumnMode);
        if (c.Padding > 0 && parent.GetChild(parent.childCount - 1).GetComponent<VerticalLayoutGroup>() is { } vlg)
            vlg.padding = new RectOffset(c.Padding, c.Padding, c.Padding, c.Padding);
    }

    // BuildPanel + PanelBgColor/PanelBorderColor (PanelElement rendering) live in WindowBuilder.Panel.cs.

    private void BuildText(TextElement t, Transform parent, WindowToken token)
    {
        if (_surface == SurfaceStyle.HudOverlay) { BuildTextHud(t, parent, token); return; }   // .HudOverlay.cs
        // Styled text (Emphasis headers + the Bold/Italic/Underline/Strikethrough flags): REAL faces in
        // every script via the game-only TMP factory (owner requirement 2026-08-18: default typography
        // must work in EVERY language; the accent-colour and synthetic-bold iterations are retired).
        // Shadow elements (HUD-halo look) and the sandbox/no-face cases keep the legacy path below.
        var styled = t.Emphasis || t.Bold || t.Italic || t.Underline || t.Strikethrough;
        // RichEmoji: the same TMP path, with the game's chat sprite asset so inline <sprite=N> draws as images
        // (WindowBuilder.RichText.cs). False (sandbox / no face / throw) → the plain Text below, literal tags.
        if (!t.Shadow && (t.RichEmoji ? TryBuildRichEmojiText(t, parent, token) : styled && TryBuildEmphasisText(t, parent, token))) return;
        var go = UGuiPrimitives.NewChild("Text", parent);
        var txt = LegacyText.Add(go);
        var anchor = t.Align switch { TextAlign.Center => TextAnchor.MiddleCenter, TextAlign.Right => TextAnchor.MiddleRight, _ => TextAnchor.MiddleLeft };
        UGuiPrimitives.ConfigureText(txt, Scaled(t.Emphasis ? 15 : 14), anchor, bold: t.Emphasis);
        if (styled) ApplyLegacyStyledFallback(txt, t);   // sandbox / no TMP face — see StyledText partial
        // Centre on the glyph GEOMETRY, not the font line-box — the OS dynamic font sits the ink low under a
        // Middle anchor, so bare text rendered ~2-3px below button labels (which already optically-centre via
        // asymmetric padding in BuildButton). alignByGeometry makes a label vertically match the buttons in a
        // Row (e.g. the layout toolbar); harmless for stacked column text.
        txt.alignByGeometry = true;
        ApplyMenuFont(txt);
        // Window text WRAPS within its width (HUD default is Overflow for short transparent-overlay text;
        // window panels have long labels/descriptions that must wrap, not spill past the frame). NoWrap keeps
        // the text on a single line — a long label (e.g. a map name in a fixed-width pane) overflows/clips at
        // the cell edge rather than wrapping into a multi-line block.
        // MaxLines: the framework breaks the lines itself at word boundaries (TextBinding.MaxLines → UGuiPrimitives.CapLines
        // → WordWrapCap) and joins them with newlines, so uGUI's own wrap stays OFF — it splits an over-long word mid-word.
        var oneLine = t.MaxLines > 0 || t.NoWrap || t.Ellipsize;
        txt.horizontalOverflow = oneLine ? HorizontalWrapMode.Overflow : HorizontalWrapMode.Wrap;   // Ellipsize = one line too
        txt.color = _assets.MenuText;
        // minWidth=0 lets a Row shrink the Text below its single-line preferred width (Wrap then engages
        // instead of overflowing the RectMask2D); flexibleWidth=0 so the Text does NOT grow to fill the row —
        // it stays natural-width and a sibling Spacer does the pushing (flexibleWidth=1 here made the label
        // grow and shoved right-aligned widgets like the Hotkeys binding cell past the frame edge). In a
        // Column the parent's childForceExpandWidth still gives the Text full width so long lines wrap.
        var le = go.AddComponent<LayoutElement>();
        if (t.Width > 0f) { le.preferredWidth = le.minWidth = t.Width; le.flexibleWidth = 0f; }   // fixed column cell
        else { le.flexibleWidth = 0f; le.minWidth = 0f; }
        PinTextHeight(le, t.Height);
        // NO RectMask2D on the label. One used to sit here (fixed-width NoWrap / Ellipsize) to clip a long line to its
        // cell, but uGUI never lets a RectMask2D clip a graphic on its OWN GameObject (MaskUtilities.
        // GetRectMaskForClippable skips a mask whose gameObject == the clippable's) — so it clipped nothing and only
        // cost a registered clipper re-evaluated every frame. Removing it changes no pixels. Ellipsize truncates via
        // the binding's re-fit; a NoWrap fixed-width label overflows its cell exactly as it always has.
        // Readability outline for chrome-less overlays — the shared recipe (also the meter bar values).
        if (t.Shadow) UGuiPrimitives.AddReadabilityOutline(go);
        token.Texts.Add(BuildTextBinding(t, txt));
        RegisterTextReskin(token, txt, t.Emphasis ? 15 : 14);
    }

    // TryBuildEmphasisText + TryBuildBoldTitle (the TMP real-bold path) live in WindowBuilder.StyledText.cs.

    // Override ConfigureText's builtin-Arial attempt with the OS dynamic font (resolved consistently in
    // both the editor sandbox and the IL2CPP player) — see WindowThemeAssets.MenuFont. No-op when null.
    private void ApplyMenuFont(Text t) { if (_assets.MenuFont != null) t.font = _assets.MenuFont; }

    // The text binding. Emphasis here is the LEGACY fallback only (sandbox / no TMP face): it carries the
    // base font + scaled size so TextBinding.Apply keeps the crisp per-script weight on a language switch.
    private TextBinding BuildTextBinding(TextElement t, Text txt)
    {
        var b = new TextBinding { C = txt, TextFn = t.Text, ColorFn = t.Color, DefaultColor = MenuTextColorFn, Emphasis = t.Emphasis, EllipsizeToRect = t.Ellipsize && t.MaxLines <= 0, MaxLines = t.MaxLines };
        // ThaiTmp is on by default (fw #169): Thai → shipped Thai face via TMP (ThaiTmpTwin); a Shadow element's readability
        // Outline becomes the twin's ThaiTmpHalo edge.
        if (t.Emphasis) { b.EmphBaseFont = _assets.MenuFont; b.EmphSize = Scaled(15); }
        return b;
    }

    // Apply the active theme's Font Scale to a base window-text size (so the Font Scale slider affects uGUI
    // windows, which previously hard-coded sizes). Window-only — the shared HUD ConfigureText isn't touched.
    private int Scaled(int baseSize) => Mathf.Max(8, Mathf.RoundToInt(baseSize * _assets.FontScale));

    // Register a re-skin closure for a window Text: re-applies the live font size (Font Scale), font, and the
    // default colour on a theme change — in place, no rebuild. (A ColorFn-bound Text gets its colour re-pulled
    // by TextBinding.Apply right after, so muted/warn texts override this default.)
    private void RegisterTextReskin(WindowToken token, Text txt, int baseSize, bool muted = false)
        => token.ReskinActions.Add(() =>
        {
            if (txt == null) return;
            txt.fontSize = Scaled(baseSize);
            if (_assets.MenuFont != null) txt.font = _assets.MenuFont;
            txt.color = muted ? _assets.MenuMuted : _assets.MenuText;
        });

    // 1 px themed divider. Horizontal: a 5 px-tall full-width slot, line centred (between rows). Vertical: a
    // 5 px-wide fixed-height slot, line centred (between columns inside a Row — the launcher's chrome panes).
    private const float VSeparatorHeight = 52f;   // launcher horizontal panes are ~2 icon rows tall
    private void BuildSeparator(Transform parent, WindowToken token, bool vertical = false)
    {
        var go = UGuiPrimitives.NewChild("Separator", parent);
        var le = go.AddComponent<LayoutElement>();
        var line = UGuiPrimitives.NewChild("Line", go.transform);
        var lrt = line.GetComponent<RectTransform>();
        if (vertical)
        {
            le.minWidth = 5f; le.preferredWidth = 5f; le.minHeight = VSeparatorHeight; le.preferredHeight = VSeparatorHeight;
            lrt.anchorMin = new Vector2(0.5f, 0f); lrt.anchorMax = new Vector2(0.5f, 1f);
            lrt.sizeDelta = new Vector2(1f, 0f); lrt.anchoredPosition = Vector2.zero;
        }
        else
        {
            le.minHeight = 5f; le.preferredHeight = 5f; le.flexibleWidth = 1f;
            lrt.anchorMin = new Vector2(0f, 0.5f); lrt.anchorMax = new Vector2(1f, 0.5f);
            lrt.sizeDelta = new Vector2(0f, 1f); lrt.anchoredPosition = Vector2.zero;
        }
        var img = line.AddComponent<Image>(); img.color = _assets.MenuBorder; img.raycastTarget = false;
        token.ReskinActions.Add(() => { if (img != null) img.color = _assets.MenuBorder; });
    }

    // Row gap. Width 0 (and no Height) → flexible (FlexibleSpace analog); Width >0 → fixed width; Height >0 →
    // fixed-height vertical gap (a little margin between Column sections, no divider line).
    private void BuildSpacer(Transform parent, float width = 0f, float height = 0f)
    {
        var go = UGuiPrimitives.NewChild("Spacer", parent);
        var le = go.AddComponent<LayoutElement>();
        if (height > 0f) { le.preferredHeight = le.minHeight = height; le.flexibleHeight = 0f; }
        if (width > 0f) { le.preferredWidth = le.minWidth = width; le.flexibleWidth = 0f; }
        else if (height <= 0f) le.flexibleWidth = 1f;
    }

    // BuildConditional, BuildList, ExpandColumnWidth → WindowBuilder.Layout.cs
}
