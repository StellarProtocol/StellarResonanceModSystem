using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Stellar.Infrastructure.Game;

// ComboBoxElement (framework 2.36.0): a searchable list (Pick) or a text field with suggestions (TypeOrPick). This file
// builds the CLOSED control; the list pop-up is .ComboBox.Popup.cs, the open/close state machine .ComboBox.Session.cs, the
// keys + filtering .ComboBox.Keys.cs, the Unity-free rules ComboBoxRules.cs (unit-tested).
//
// Reuse, not a new stack:
//  • Pick's closed pill IS the Pill dropdown trigger (BuildPillTrigger, .Dropdown.Pill.cs) with its own caption func.
//  • The text field IS UGuiTextInput in single-line mode — focus, caret, IME, per-keystroke onChange, Enter submit with the
//    submit grace, and the keyboard gate that keeps typing (and ↑/↓/Enter/Esc) away from the game while it is focused.
//    The combo rides on the field's per-frame tick through UGuiTextInput.Companion instead of registering a new ticker list.
//  • The list lives on the dropdown's root pop-up canvas (BuildDropdownPopupLayer, sorting 32766) and IS the builder's
//    "open dropdown" (_openDropdownLayer): one pop-up per canvas, the ticker's hover modality, the layout editor's
//    press guard (DropdownPanelName) and CloseOpenPopups on edit-exit all apply unchanged.
//
// Pick: the pill and a hidden field share one host. Opening hides the pill and shows the field at the pill's width in the
// same slot (no layout jump), then focuses it. TypeOrPick: the field is always shown, with a round ▾ button inside its
// right edge. In both, the field's 1 px ring is accent while it has focus and neutral otherwise.
internal sealed partial class WindowBuilder
{
    private const int   ComboRadius       = 13;    // field corners = the capsule pill (height/2 − 1, see BubbleGeometry)
    private const float ComboTextPad      = 12f;   // text inset from the left edge (prototype padding-left)
    private const float ComboChevronInset = 10f;   // Pick: ▾ right inset inside the open field
    private const float ComboButtonSize   = 22f;   // TypeOrPick: the round ▾ button
    private const float ComboButtonInset  = 3f;
    private const float ComboTextGap      = 6f;    // text → ▾

    // The InputElement field look (BuildInput): dark rounded inset, fixed light text — the field bg is always dark.
    private static readonly Color ComboInputBg = new(0.05f, 0.07f, 0.10f, 0.95f);
    private static readonly Color ComboInputText = new(0.92f, 0.94f, 0.97f, 1f);

    // The combo whose list is open (null = none). One pop-up per canvas: it shares _openDropdownLayer with the dropdowns.
    private ComboBox? _openCombo;

    /// <summary>True while a combo box list is open: the ticker gives that Esc to the combo only (no pop-up window dismiss,
    /// confirm cancel or overlay Esc on the same press).</summary>
    internal bool ComboOwnsEscape => _openCombo != null && _openCombo.IsOpen;

    private void BuildComboBox(ComboBoxElement cb, Transform parent, WindowToken token)
    {
        // One host so the pill/field swap is one slot to the parent layout (an inactive child takes no room).
        // Width behaves like the Pill DropdownElement's bubble: the host reports flexibleWidth 0 (its LayoutElement out-ranks
        // the HLG's own report), so a Row never stretches it and Width stays its preferred/min width; but a parent that
        // FORCE-expands (CellElement(Weight: n), a Column) widens the host, and childForceExpandWidth passes that width on
        // to the pill / field (+ its ▾), whose own flexibleWidth is 0. Without it the host filled the cell and its child didn't.
        var host = UGuiPrimitives.NewChild("ComboBox", parent);
        host.AddComponent<LayoutElement>().flexibleWidth = 0f;
        var hlg = host.AddComponent<HorizontalLayoutGroup>();
        hlg.spacing = 0f; hlg.childAlignment = TextAnchor.MiddleLeft;
        hlg.childControlWidth = true; hlg.childControlHeight = true;
        hlg.childForceExpandWidth = true; hlg.childForceExpandHeight = false;

        var combo = new ComboBox(this, cb, token);
        if (cb.Mode == ComboBoxMode.Pick)
            combo.Pill = BuildPillTrigger(new PillTriggerSpec(() => cb.Caption?.Invoke() ?? "", cb.Width, ComboRadius, combo.OpenFromPill)
            {
                Enabled = cb.Enabled, Placeholder = cb.CaptionIsPlaceholder,
            }, host.transform, token).gameObject;
        BuildComboField(combo, cb, host.transform, token);
    }

    private void BuildComboField(ComboBox combo, ComboBoxElement cb, Transform host, WindowToken token)
    {
        var pick = cb.Mode == ComboBoxMode.Pick;
        var field = new UGuiTextInput(onSubmit: combo.OnSubmit, onChange: combo.OnTextChanged);
        var go = field.Build(host, singleLine: true);
        var le = go.GetComponent<LayoutElement>() ?? go.AddComponent<LayoutElement>();
        le.preferredWidth = cb.Width > 0f ? cb.Width : 120f; le.flexibleWidth = 0f;   // Pick + hug: re-set to the pill at open
        if (cb.Width > 0f) le.minWidth = cb.Width;   // = the Pill trigger's floor (its fixed inner Cell); a stretching host only widens
        field.SetFont(_assets.MenuFont);
        field.ApplyStyle(_assets.BubbleBg(ComboRadius) ?? _assets.Capsule, ComboInputBg, ComboInputText, ComboTextPad);
        field.ReserveRight(pick ? ComboChevronInset + PillDdChevronW + ComboTextGap
            : ComboButtonInset + ComboButtonSize + ComboTextGap, ComboTextPad);
        combo.Field = field; combo.FieldGo = go;
        field.Companion = combo;
        _registerField?.Invoke(field);
        token.Fields.Add(field);
        combo.Ring = AddComboRing(go.transform, token, combo);
        if (pick) { AddComboChevron(go.transform, token); go.SetActive(false); return; }
        AddComboToggle(combo, go.transform, token);
        BindTypeOrPickField(combo, cb, token);
    }

    // TypeOrPick: Value / Placeholder / Enabled ride on the same diffed FieldBinding an InputElement uses.
    private void BindTypeOrPickField(ComboBox combo, ComboBoxElement cb, WindowToken token)
    {
        var field = combo.Field;
        var get = cb.Value ?? (() => "");
        var initial = get() ?? "";
        field.SetText(initial);
        var ph = cb.Placeholder?.Invoke() ?? "";
        if (ph.Length > 0) field.SetPlaceholder(ph);
        System.Func<bool>? locked = cb.Enabled != null ? () => !cb.Enabled() : null;
        var isLocked = locked?.Invoke() ?? false;
        if (isLocked) field.SetLocked(true);
        combo.Binding = new FieldBinding
        {
            Field = field, Get = get, Last = initial, PlaceholderFn = cb.Placeholder, LastPlaceholder = ph,
            LockedFn = locked, LastLocked = isLocked,
        };
        token.FieldSyncs.Add(combo.Binding);
    }

    // The field's 1 px edge (BubbleOutline at the field radius, drawn over the bg): accent while focused, neutral otherwise.
    // ComboBox.SetRingFocused flips it on the focus edge; a theme switch re-tints it.
    private Image AddComboRing(Transform field, WindowToken token, ComboBox combo)
    {
        var go = UGuiPrimitives.NewChild("Ring", field);
        UGuiPrimitives.Stretch(go);
        go.AddComponent<LayoutElement>().ignoreLayout = true;
        var img = go.AddComponent<Image>();
        if (_assets.BubbleOutline(ComboRadius) is { } edge) { img.sprite = edge; img.type = Image.Type.Sliced; }
        img.raycastTarget = false;
        img.color = ComboRingColor(combo.Element.Mode == ComboBoxMode.Pick);   // see ComboBox.SetRingFocused
        token.ReskinActions.Add(combo.ReapplyRing);
        return img;
    }

    private Color ComboRingColor(bool focused) => focused ? _assets.MenuAccent : ToColor(PillNeutral());

    // Pick: the muted ▾ stays at the right of the open field, where it sat on the pill.
    private void AddComboChevron(Transform field, WindowToken token)
    {
        var go = UGuiPrimitives.NewChild("Chevron", field);
        go.AddComponent<LayoutElement>().ignoreLayout = true;
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1f, 0.5f);
        rt.anchoredPosition = new Vector2(-ComboChevronInset, 0f);
        rt.sizeDelta = new Vector2(PillDdChevronW, PillDdChevronH);
        var img = go.AddComponent<Image>();
        img.sprite = PillChevronSprite(); img.raycastTarget = false;
        img.color = _assets.MenuMuted;
        token.ReskinActions.Add(() => { if (img != null) img.color = _assets.MenuMuted; });
    }

    // TypeOrPick: a round Neutral ▾ button inside the field's right edge. A Button child of the field: the EventSystem
    // routes its press to the button (the topmost raycast hit), not into the field. Colours poll at refresh (SwatchBinding,
    // diffed): Neutral, hover wash, recessed while disabled. ClearSelectionAfterClick: the house rule for window clicks.
    private void AddComboToggle(ComboBox combo, Transform field, WindowToken token)
    {
        var go = UGuiPrimitives.NewChild("ComboToggle", field);
        go.AddComponent<LayoutElement>().ignoreLayout = true;
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1f, 0.5f);
        rt.anchoredPosition = new Vector2(-ComboButtonInset, 0f);
        rt.sizeDelta = new Vector2(ComboButtonSize, ComboButtonSize);
        var bg = go.AddComponent<Image>();
        if (_assets.BubbleBg((int)(ComboButtonSize / 2f) - 1) is { } round) { bg.sprite = round; bg.type = Image.Type.Sliced; }
        bg.raycastTarget = true;
        var btn = go.AddComponent<Button>(); btn.targetGraphic = bg; btn.transition = Selectable.Transition.None;
        DisableKeyboardNav(btn);
        var hovered = false;
        var cb = combo.Element;
        ColorRgba Fill() => !(cb.Enabled?.Invoke() ?? true) ? PillDisabledFill()
            : hovered ? Over(WithA(_assets.MenuText, 0.08f), PillNeutral()) : PillNeutral();
        bg.color = ToColor(Fill());   // after AddComponent<Button> (OnEnable white-snap)
        token.Swatches.Add(new SwatchBinding { Img = bg, Get = Fill });
        _registerHover?.Invoke(rt, on => hovered = on);
        btn.onClick.AddListener((UnityAction)(() => { combo.OnToggleClick(); ClearSelectionAfterClick(); }));

        var chev = UGuiPrimitives.NewChild("Chevron", go.transform);
        var crt = chev.GetComponent<RectTransform>();
        crt.anchorMin = crt.anchorMax = crt.pivot = new Vector2(0.5f, 0.5f);
        crt.anchoredPosition = new Vector2(0f, -0.5f);   // optical: a down-pointing triangle reads high when box-centred
        crt.sizeDelta = new Vector2(PillDdChevronW, PillDdChevronH);
        var img = chev.AddComponent<Image>();
        img.sprite = PillChevronSprite(); img.raycastTarget = false; img.color = _assets.MenuMuted;
        token.ReskinActions.Add(() => { if (img != null) img.color = _assets.MenuMuted; });
    }
}
