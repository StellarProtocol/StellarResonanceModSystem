using System;
using System.Collections.Generic;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Stellar.Infrastructure.Game;

// DropdownElement.Style == Pill: the Stellar Design Language look (Stellar-Design-Language.md §3/§4) for the same
// dropdown behaviour. Only the two visuals differ from Classic: the trigger and the option panel. Opening, the root
// popup canvas, the blocker, Escape/outside-click dismiss, PositionDropdown and the MaxVisibleRows scroll are the
// shared Classic code (.Dropdown.cs), so the two styles can't drift behaviourally. Classic never reaches this file.
//
// Colours are the house-style tokens, computed from the LIVE theme (_assets.Menu*) on every call — the trigger's
// funcs are polled each refresh (BubbleBinding / TextBinding), so a theme switch repaints it with no rebuild; the
// popup is transient and reads them once per open.
internal sealed partial class WindowBuilder
{
    private const float PillDdHeight     = 28f;   // trigger height (the house PillButton height)
    private const float PillDdPadX       = 12f;   // trigger inset each side of the caption / chevron
    private const float PillDdChevronGap = 6f;    // caption → ▾
    private const float PillDdChevronW   = 8f;    // ▾ image size (canvas units) — ChatTools' composer chevron size
    private const float PillDdChevronH   = 5f;
    private const int   PillDdFontSize   = 13;    // bold 13 stays under the 28 px strut (house PillButton rule)
    // Optical nudge of the caption, in px UP (negative = down; see LiftPillCaption). With the TMP line box centred the
    // bold-13 cap-height band sits ~1 px HIGH of the pill's centre. Measured in-game at UI scale 1 with a +2 lift: caps
    // (no descenders) spanned rows 6..15 of 28, i.e. ~3 px high, so the box-centred original was ~1 px high → −1.
    // ⚠ Measure on a caption WITHOUT descenders: a 'y'/'g' tail drags the ink box down and reads as "too low".
    private const float PillDdCaptionLift = -1f;
    private const int   PillDdPanelRadius = 8;
    private const int   PillDdPanelPad   = 4;
    private const int   PillDdItemRadius = 5;
    private const float PillDdItemHeight = 26f;
    private const float PillDdItemGap    = 2f;

    // Baked once: a white anti-aliased down-pointing chevron, tinted MenuMuted at the use-site (see PillChevronSprite).
    private static Sprite? _pillChevronSprite;

    // What a house pill trigger shows and does (the Pill dropdown and the Pick-mode combo box share one builder). A
    // record struct: STELLAR0003 caps BuildPillTrigger at 5 parameters. Null colour funcs = the built-in look; Enabled
    // null = always enabled (the dropdown never sets it, so its trigger is unchanged).
    private readonly record struct PillTriggerSpec(Func<string> Caption, float Width, float CornerRadius, Action<WindowRect> OnClick)
    {
        public Func<ColorRgba>? RestFill { get; init; }
        public Func<ColorRgba>? HoverFill { get; init; }
        public Func<ColorRgba>? LabelColor { get; init; }
        public Func<bool>? Enabled { get; init; }
        // ComboBoxElement.CaptionIsPlaceholder (2.37.0): a muted, regular-weight prompt at the left, the ▾ at the right.
        public bool Placeholder { get; init; }
    }

    private void BuildPillDropdownTrigger(DropdownElement dd, Transform parent, WindowToken token)
        // DropdownElement.FillColorFn / HoverFillColorFn / LabelColorFn (2.30.0, opt-in): null = the built-in look.
        => BuildPillTrigger(new PillTriggerSpec(() => PillDdCaption(dd), dd.Width, dd.CornerRadius, rect => OpenDropdown(token, rect, dd))
        {
            RestFill = dd.FillColorFn, HoverFill = dd.HoverFillColorFn, LabelColor = dd.LabelColorFn,
        }, parent, token);

    // Trigger: Bubble{FillColorFn} → Selectable{Bare} → Row[strut, bold caption, ▾, strut] — the house PillButton
    // composed from the framework's own elements, so the rounded fill, polled caption, live colours, hover and click
    // all reuse the validated Bubble/Selectable/Text paths. Bare: no inset and no default hover wash (the hover is the
    // fill change below), so the 28 px strut IS the height. The click delivers the Selectable's screen rect (the whole
    // pill — Bare has no padding) so the popup anchors exactly under it, like Classic's OnClickWithRect.
    // Corners: DropdownElement.CornerRadius 0 = Bubble's shared 3 px chip (the 2.28 look, kept for existing plugins);
    // > 0 bakes the fill sprite at that radius, CAPPED at height/2 − 1 = 13: the sliced fill's min size is 2r+2, so
    // r = 14 drew a 30 px pill (measured in-game). Any request ≥ 13 is the same exact 28 px capsule; 0 stays 0. The fill is the trigger's ONLY visual — the Bare
    // Selectable paints clear in every state, there is no outline or press tint — so rounding it rounds rest AND hover.
    // Disabled (spec.Enabled false): the recessed fill + faint label/▾ (Stellar-Design-Language rule 22), no hover, no click.
    // Returns the pill's root (the Bubble) so a caller can hide/show it.
    // The caption + ▾ GROUP is centred in the pill (house PillButton: Row(Center)). The caption hugs its text.
    // The ▾ is an IMAGE, not a glyph: the TMP bold face has no "▾" — in-game a TMP "▾" reported a ZERO preferred
    // size (first 0×0, then 10×0 inside a Width-10 Cell, whose VLG gives a child its PREFERRED height) and drew
    // nothing; a plain Text "▾" falls back to a taller OS face and grows the row (ChatTools hit both → 8×5 image).
    // The slot is a fixed 8×5 Spacer placeholder; AttachPillChevron hangs the tinted image on it after the build.
    // 0.01 gaps = a real zero gap (Gap 0 means the default 8).
    private Transform BuildPillTrigger(PillTriggerSpec spec, Transform parent, WindowToken token)
    {
        var hovered = false;
        bool En() => spec.Enabled?.Invoke() ?? true;
        ColorRgba Rest() => !En() ? PillDisabledFill() : spec.RestFill?.Invoke() ?? PillNeutral();
        ColorRgba Fill() => !hovered || !En() ? Rest() : spec.HoverFill?.Invoke() ?? Over(WithA(_assets.MenuText, 0.08f), Rest());
        ColorRgba Label() => !En() ? PillDisabledLabel() : spec.LabelColor?.Invoke()
            ?? (spec.Placeholder ? ToRgba(_assets.MenuMuted) : EnsureContrast(ToRgba(_assets.MenuText), Fill(), 4.5f));
        var group = PillCaptionGroup(spec, () => Label());
        // Width 0 → the pill hugs the group; Width > 0 → a fixed inner Cell makes the pill exactly Width, the group centred
        // in it (a caption longer than the room shrinks toward its min width 0 and is ellipsized).
        var inner = spec.Width > 0f ? Mathf.Max(0f, spec.Width - 2f * PillDdPadX) : 0f;
        var row = new RowElement(new HudElement[]
        {
            new SpacerElement(PillDdPadX, PillDdHeight - 2f * Mathf.Abs(PillDdCaptionLift)),   // + the nudge padding = 28
            inner > 0f ? new CellElement(group, Width: inner) : group,
            new SpacerElement(PillDdPadX, PillDdHeight - 2f * Mathf.Abs(PillDdCaptionLift)),
        }, Gap: 0.01f, Justify: RowJustify.Center);

        var pill = new BubbleElement(new SelectableElement(row, OnClick: () => { })
        {
            Bare = true,
            OnHover = on => hovered = on,
            OnClickWithRect = rect =>
            {
                if (!En() || SuppressClickInEditMode(token)) return;   // Classic gets edit-mode from BuildButton; Selectable doesn't
                spec.OnClick(rect);
            },
        })
        {
            FillColorFn = () => Fill(), PaddingX = 0f, PaddingY = 0f, CornerRadius = BubbleGeometry.CapRadius(spec.CornerRadius, PillDdHeight),
        };
        BuildElement(pill, parent, token);
        var bubble = parent.GetChild(parent.childCount - 1);
        // The ▾ follows a custom caption colour; with an Enabled func it also dims while disabled (polled per refresh).
        var chevronColor = spec.Enabled == null ? spec.LabelColor
            : () => !En() ? PillDisabledLabel() : spec.LabelColor?.Invoke() ?? ToRgba(_assets.MenuMuted);
        AttachPillChevron(bubble, inner > 0f, token, chevronColor);
        return bubble;
    }


    // The trigger's caption + gap + ▾ slot (index 2 — see AttachPillChevron). Placeholder (2.37.0): the caption cell takes
    // the room left of the ▾ (a weighted cell inside the fixed inner cell), so the prompt sits at the left and the ▾ at the
    // right, the house picker-pill look. A hugging pill (Width 0) has no room to share: its prompt stays a hugging caption.
    private RowElement PillCaptionGroup(PillTriggerSpec spec, Func<ColorRgba> label)
    {
        var caption = new TextElement(spec.Caption, Color: () => label(),
            NoWrap: true, FontSize: PillDdFontSize) { Bold = !spec.Placeholder, Ellipsize = spec.Width > 0f };
        var spread = spec.Placeholder && spec.Width > 0f;
        return new RowElement(new HudElement[]
        {
            spread ? new CellElement(caption, Weight: 1f) : caption,
            new SpacerElement(PillDdChevronGap, 0f),
            new SpacerElement(PillDdChevronW, PillDdChevronH),
        }, Gap: 0.01f, Justify: spread ? RowJustify.Left : RowJustify.Center);
    }

    private static string PillDdCaption(DropdownElement dd)
    {
        var opts = dd.Options();
        var i = dd.Selected();
        return opts != null && i >= 0 && i < opts.Count ? opts[i] : "";
    }

    // Find the ▾ placeholder in the tree just built and hang the chevron image on it. The path is fixed by the
    // composition above: Bubble → [0] Selectable → [0] Row → [1] (Cell → [0])? group Row → [2] slot Spacer (Bubble adds
    // its content as child 0 and no outline here; a Bare Selectable adds no bar). Guarded: a mismatch just omits the ▾.
    // A custom caption colour (DropdownElement.LabelColorFn) also tints the ▾, polled per refresh through a diffed
    // SwatchBinding (writes only on change); otherwise it stays MenuMuted, re-tinted on a theme switch.
    private void AttachPillChevron(Transform bubble, bool hasInnerCell, WindowToken token, Func<ColorRgba>? labelColor)
    {
        static Transform? Child(Transform? t, int i) => t != null && t.childCount > i ? t.GetChild(i) : null;
        var group = Child(Child(Child(bubble, 0), 0), 1);
        if (hasInnerCell) group = Child(group, 0);
        var slot = Child(group, 2);
        if (slot == null) return;
        var go = UGuiPrimitives.NewChild("Chevron", slot);
        UGuiPrimitives.Stretch(go);
        go.AddComponent<LayoutElement>().ignoreLayout = true;
        var img = go.AddComponent<Image>();
        img.sprite = PillChevronSprite(); img.raycastTarget = false;
        img.color = _assets.MenuMuted;
        if (labelColor != null) token.Swatches.Add(new SwatchBinding { Img = img, Get = labelColor });
        else token.ReskinActions.Add(() => { if (img != null) img.color = _assets.MenuMuted; });   // live theme switch
        LiftPillCaption(Child(Child(bubble, 0), 0), go.GetComponent<RectTransform>());
    }

    // Optical centring: centre the caption's cap-height band, not its TMP line box. The outer Row's struts are
    // 28 − 2·|lift| high and the Row gets 2·|lift| of padding (BOTTOM to move the content up, TOP to move it down), so
    // the pill stays exactly 28 px while the Row centres its content |lift| px off-centre. The ▾ is pushed back the
    // other way by the same amount (an ignoreLayout child, so the offset survives layout passes) and so stays on the
    // pill's centre, level with the caps. Pill style only; Classic never reaches this file.
    private static void LiftPillCaption(Transform? outerRow, RectTransform? chevron)
    {
        if (outerRow == null || outerRow.GetComponent<HorizontalLayoutGroup>() is not { } hlg) return;
        var pad = Mathf.RoundToInt(2f * Mathf.Abs(PillDdCaptionLift));
        hlg.padding = PillDdCaptionLift >= 0f ? new RectOffset(0, 0, 0, pad) : new RectOffset(0, 0, pad, 0);
        if (chevron == null) return;
        chevron.offsetMin -= new Vector2(0f, PillDdCaptionLift);
        chevron.offsetMax -= new Vector2(0f, PillDdCaptionLift);
    }

    // 4× supersampled triangle (top edge full width → point at the bottom), white with AA coverage in alpha, bilinear.
    private static Sprite PillChevronSprite()
    {
        if (_pillChevronSprite != null) return _pillChevronSprite;
        const int W = 32, H = 20, S = 4;
        var t = new Texture2D(W, H, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear };
        for (var y = 0; y < H; y++)
            for (var x = 0; x < W; x++)
            {
                var hit = 0;
                for (var sy = 0; sy < S; sy++)
                    for (var sx = 0; sx < S; sx++)
                    {
                        var fx = x + (sx + 0.5f) / S;
                        var depth = H - (y + (sy + 0.5f) / S);        // 0 at the top edge (texture y is bottom-up)
                        var half = W * 0.5f * (1f - depth / H);       // half-width shrinks linearly to the point
                        if (Mathf.Abs(fx - W * 0.5f) <= half) hit++;
                    }
                t.SetPixel(x, y, new Color(1f, 1f, 1f, hit / (float)(S * S)));
            }
        t.Apply();
        _pillChevronSprite = Sprite.Create(t, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f));
        _pillChevronSprite.hideFlags = HideFlags.HideAndDontSave;   // static cache: must survive a scene-switch asset sweep
        return _pillChevronSprite;
    }

    // Option panel: rounded Panel-coloured card with a 1 px Neutral ring (BubbleBg / BubbleOutline sprites at the same
    // radius — the BubbleElement mechanism), 4 px padding, fixed-height rounded rows. Same skeleton as the Classic
    // BuildDropdownPanel (anchors, VLG + ContentSizeFitter, MaxVisibleRows scroll, PositionDropdown) so the flip/clamp
    // and the capped scroll behave identically.
    private GameObject BuildPillDropdownPanel(Transform layer, WindowRect anchor, IReadOnlyList<string> opts, DropdownElement dd, WindowToken token)
    {
        var panel = UGuiPrimitives.NewChild(DropdownPanelName, layer);   // same name → the layout editor's press guard
        var prt = panel.GetComponent<RectTransform>();
        prt.anchorMin = prt.anchorMax = new Vector2(0f, 1f);
        prt.pivot = new Vector2(0f, 1f);

        var vlg = panel.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(PillDdPanelPad, PillDdPanelPad, PillDdPanelPad, PillDdPanelPad); vlg.spacing = PillDdItemGap;
        vlg.childControlWidth = true; vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true; vlg.childForceExpandHeight = false;
        vlg.childAlignment = TextAnchor.UpperLeft;
        var csf = panel.AddComponent<ContentSizeFitter>();
        csf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        AddPillPanelChrome(panel.transform);
        // Panel outer width ≈ the trigger's (minus the 2×4 padding), never narrower than Classic's 80 floor.
        var minW = Mathf.Max(anchor.Width - 2f * PillDdPanelPad, 80f);
        var selected = dd.Selected();
        var itemParent = dd.MaxVisibleRows > 0 && opts.Count > dd.MaxVisibleRows
            ? BuildDropdownScroll(panel, minW, dd.MaxVisibleRows, token, (PillDdItemHeight, PillDdItemGap))
            : panel.transform;

        for (var i = 0; i < opts.Count; i++)
        {
            var idx = i;   // capture per item for the pick closure
            BuildPillDropdownItem(itemParent, opts[i], i == selected, minW, () =>
            {
                CloseDropdown();
                try { dd.OnSelect(idx); }
                catch (Exception ex) { DropdownPickThrewDiag(ex); }   // never let a plugin callback break the overlay
                ClearSelectionAfterClick();
            });
        }

        panel.transform.SetAsLastSibling();
        PositionDropdown(prt, anchor);
        return panel;
    }

    // Rounded fill + 1 px ring, both stretched + ignoreLayout (never measured). The fill stays raycastable (as Classic's
    // chrome) so a press on the panel padding doesn't fall through to the blocker and close the list.
    private void AddPillPanelChrome(Transform panel)
    {
        var bgGo = UGuiPrimitives.NewChild("Bg", panel);
        UGuiPrimitives.Stretch(bgGo);
        bgGo.AddComponent<LayoutElement>().ignoreLayout = true;
        var bg = bgGo.AddComponent<Image>();
        if (_assets.BubbleBg(PillDdPanelRadius) is { } fill) { bg.sprite = fill; bg.type = Image.Type.Sliced; }
        bg.color = ToColor(PillPanel()); bg.raycastTarget = true;

        var ringGo = UGuiPrimitives.NewChild("Edge", panel);
        UGuiPrimitives.Stretch(ringGo);
        ringGo.AddComponent<LayoutElement>().ignoreLayout = true;
        var ring = ringGo.AddComponent<Image>();
        if (_assets.BubbleOutline(PillDdPanelRadius) is { } edge) { ring.sprite = edge; ring.type = Image.Type.Sliced; }
        ring.color = ToColor(PillNeutral()); ring.raycastTarget = false;
    }

    // One option row: a rounded chip, transparent at rest (selected = accent wash + bold), MenuText@0.08 hover wash.
    // Hover is ticker-driven via _registerHover (as Classic's BuildDropdownItem — the EventSystem ColorTint path is
    // unreliable here). bg.color is set AFTER AddComponent<Button>: Button.OnEnable snaps targetGraphic to white.
    private void BuildPillDropdownItem(Transform parent, string text, bool active, float minW, Action onPick)
    {
        var go = UGuiPrimitives.NewChild("DropdownItem", parent);
        var le = go.AddComponent<LayoutElement>();
        le.flexibleWidth = 1f; le.minWidth = minW;
        le.minHeight = le.preferredHeight = PillDdItemHeight; le.flexibleHeight = 0f;   // fixed row → exact scroll cap
        var bg = go.AddComponent<Image>();
        if (_assets.BubbleBg(PillDdItemRadius) is { } chip) { bg.sprite = chip; bg.type = Image.Type.Sliced; }
        bg.raycastTarget = true;
        var btn = go.AddComponent<Button>(); btn.targetGraphic = bg; btn.transition = Selectable.Transition.None;
        DisableKeyboardNav(btn);
        var rest = active ? WithAlpha(_assets.MenuAccent, 0.28f) : Color.clear;
        var hover = active ? WithAlpha(_assets.MenuAccent, 0.36f) : WithAlpha(_assets.MenuText, 0.08f);
        bg.color = rest;   // after AddComponent<Button> (OnEnable white-snap)
        btn.onClick.AddListener((UnityAction)(() => onPick()));   // onPick calls ClearSelectionAfterClick
        _registerHover?.Invoke(go.GetComponent<RectTransform>(), on => { if (bg != null) bg.color = on ? hover : rest; });

        // Label host: no ContentSizeFitter — the fixed LayoutElement height above owns the row (a CSF inside the
        // panel's height-controlling VLG is the per-frame-rebuild anti-pattern). MiddleLeft centres the label vertically.
        var hlg = go.AddComponent<HorizontalLayoutGroup>();
        hlg.padding = new RectOffset(8, 8, 0, 0); hlg.spacing = 0f;
        hlg.childControlWidth = true; hlg.childControlHeight = true;
        hlg.childForceExpandWidth = true; hlg.childForceExpandHeight = false;
        hlg.childAlignment = TextAnchor.MiddleLeft;
        BuildPillItemLabel(go.transform, text, active);
    }

    // Item label: the TMP styled face (regular, or bold for the selected row) so both weights share one face; falls
    // back to the legacy Menu-font Text (bold via the per-script emphasis style) when TMP is unavailable.
    private void BuildPillItemLabel(Transform parent, string text, bool bold)
    {
        var size = Scaled(PillDdFontSize);
        var h = StyledTextFactory.CreateBold?.Invoke(parent,
            new StyledTextSpec(text, size, _assets.MenuText, wrap: false) { Bold = bold });
        if (h?.Go != null) return;
        var labelGo = UGuiPrimitives.NewChild("Label", parent);
        var label = LegacyText.Add(labelGo);
        UGuiPrimitives.ConfigureText(label, size, TextAnchor.MiddleLeft, bold: false);
        label.alignByGeometry = true; ApplyMenuFont(label); label.color = _assets.MenuText;
        LegacyText.SetStatic(label, text);   // Thai → shipped Thai face (TMP twin); only when the TMP pill text was unavailable
        label.fontStyle = UGuiPrimitives.EmphasisStyle(bold, text);
    }

    // ── house-style colour tokens (Stellar-Design-Language.md §3), from the live theme ──────────────────────────────
    // Same math as the plugins' Plugin.Style.cs (Over / Mix / EnsureContrast); pure struct math, no allocation.
    private ColorRgba PillPanel() => Over(new ColorRgba(0f, 0f, 0f, 0.20f), ToRgba(_assets.MenuBackground));
    private ColorRgba PillNeutral() => Over(WithA(_assets.MenuMuted, 0.22f), PillPanel());
    // Disabled = RECESSED (rule 22, StellarStyle.DisabledFill / DisabledLabel): black@0.28 sunk into the panel, and the
    // text at ~32 % raised until it reaches 2:1 on that fill, so it is always dimmer than a pressable label.
    private ColorRgba PillDisabledFill() => Over(new ColorRgba(0f, 0f, 0f, 0.28f), PillPanel());
    private ColorRgba PillDisabledLabel()
    {
        var bg = PillDisabledFill();
        var lb = Luminance(bg);
        var a = 0.32f;
        while (a < 1f && Contrast(Luminance(Over(WithA(_assets.MenuText, a), bg)), lb) < 2f) a += 0.04f;
        return Over(WithA(_assets.MenuText, Mathf.Min(1f, a)), bg);
    }

    private static ColorRgba ToRgba(Color c) => new(c.r, c.g, c.b, c.a);
    private static Color ToColor(ColorRgba c) => new(c.R, c.G, c.B, c.A);
    private static ColorRgba WithA(Color c, float a) => new(c.r, c.g, c.b, a);
    private static Color WithAlpha(Color c, float a) => new(c.r, c.g, c.b, a);

    // a → b by t, opaque.
    private static ColorRgba Mix(ColorRgba a, ColorRgba b, float t)
        => new(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t, 1f);

    // Alpha-composite fg (its A = coverage) over an opaque bg.
    private static ColorRgba Over(ColorRgba fg, ColorRgba bg) => Mix(bg, fg with { A = 1f }, fg.A);

    // Nudge fg toward white (dark bg) or black (light bg) in 15% steps until it reaches minRatio against bg (WCAG).
    private static ColorRgba EnsureContrast(ColorRgba fg, ColorRgba bg, float minRatio)
    {
        var lb = Luminance(bg);
        var target = lb < 0.179f ? new ColorRgba(1f, 1f, 1f, 1f) : new ColorRgba(0f, 0f, 0f, 1f);   // equal-contrast point
        for (var i = 0; i < 12 && Contrast(Luminance(fg), lb) < minRatio; i++) fg = Mix(fg, target, 0.15f);
        return fg with { A = 1f };
    }

    private static float Contrast(float la, float lb) => (Mathf.Max(la, lb) + 0.05f) / (Mathf.Min(la, lb) + 0.05f);
    private static float Luminance(ColorRgba c) => 0.2126f * Lin(c.R) + 0.7152f * Lin(c.G) + 0.0722f * Lin(c.B);
    private static float Lin(float v) => v <= 0.04045f ? v / 12.92f : Mathf.Pow((v + 0.055f) / 1.055f, 2.4f);
}
