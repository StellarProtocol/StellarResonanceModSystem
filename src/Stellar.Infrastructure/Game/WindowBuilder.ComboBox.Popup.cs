using System.Collections.Generic;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Stellar.Infrastructure.Game;

// ComboBoxElement list pop-up: the Pill dropdown's panel (root pop-up canvas, rounded Panel card + 1 px Neutral edge,
// 4 px padding, 26 px rounded rows, accent-washed selected row, the shared MaxVisibleRows scroll viewport) with three
// additions: an optional picture slot + right-aligned muted text per row, a keyboard highlight (hover wash + thin accent
// ring), and the empty / hint lines (2.38 row extras — picture, tag chip, action — in .ComboBox.RowExtras.cs). Rows are
// NOT pooled: every row of the snapshot is built ONCE at open (or on a re-read after a row action); a keystroke only toggles rows,
// rewrites the labels that carry the match markup and resizes the viewport (no per-frame work, nothing rebuilt).
// The direction (below the field, or above when the full list doesn't fit below) is chosen once at open so the list
// doesn't jump sides while it shrinks under the typing.
internal sealed partial class WindowBuilder
{
    private const float ComboListGap = 4f;      // field → list (prototype margin-top)
    private const int   ComboHintFont = 12;     // hint + right text (prototype 11.5–12 px)
    private const float ComboIconSize = 16f;
    private const float ComboDotSize = 8f;

    private sealed partial class ComboBox
    {
        private sealed class RowView
        {
            public GameObject Go = null!;
            public Image Bg = null!;
            public Image Ring = null!;
            public ComboLabel Label = null!;
            public string Raw = "";
            public string Value = "";
            public Color Rest, Hover;
            public bool Hovered, Highlighted, Visible;
        }

        private GameObject? _layer;
        private RectTransform? _panel;
        private RectTransform? _content;     // scroll content (null = rows sit directly on the panel)
        private ScrollRect? _scroll;
        private LayoutElement? _scrollLe;
        private int _cap;
        private GameObject? _empty;
        private GameObject? _hint;
        private ComboLabel? _hintLabel;
        private string? _hintTyped, _hintHighlighted;
        private string _markOpen = "", _markClose = "";
        private WindowRect _anchor;
        private bool _up;
        private readonly List<RowView> _rows = new();
        private readonly List<string> _keys = new();

        internal GameObject? Layer => _layer;

        // Build the whole list for a fresh snapshot of Rows(). False = nothing to show (TypeOrPick with no rows and no
        // empty/hint text) or no canvas; the caller then stays closed.
        private bool BuildPopup(WindowRect anchor)
        {
            var canvasRoot = _token.Rect != null ? _token.Rect.transform.parent : null;
            if (canvasRoot == null) return false;
            var rows = Element.Rows() ?? System.Array.Empty<ComboRow>();
            var emptyText = Element.EmptyText?.Invoke();
            _hintTyped = Element.HintTyped?.Invoke();
            _hintHighlighted = Element.HintHighlighted?.Invoke();
            var hasHint = !string.IsNullOrEmpty(_hintTyped) || !string.IsNullOrEmpty(_hintHighlighted);
            if (Mode == ComboBoxMode.TypeOrPick && rows.Count == 0 && string.IsNullOrEmpty(emptyText) && !hasHint) return false;

            _b.CloseDropdown();   // one pop-up per canvas (a dropdown, or another combo — which notices on its tick)
            _anchor = anchor;
            _layer = BuildDropdownPopupLayer(canvasRoot);
            _b._openDropdownLayer = _layer;   // = "the open pop-up": hover modality, CloseOpenPopups, one-at-a-time
            _b._openDropdownOwner = _token;   // the StellarHud scene hide closes a hidden window's pop-up (WindowRenderer.SceneHud.cs)
            var sf = Mathf.Max(0.01f, _layer.GetComponent<Canvas>().scaleFactor);
            var w = (Element.ListWidth > 0f ? Element.ListWidth : anchor.Width / sf) - 2f * PillDdPanelPad;
            _panel = BuildComboPanel(_layer.transform);
            _cap = Element.MaxVisibleRows;
            var itemParent = _cap > 0 && rows.Count > _cap ? BuildComboScroll(w) : _panel;
            BuildRows(itemParent, rows, Mathf.Max(80f, w));
            if (!string.IsNullOrEmpty(emptyText)) _empty = BuildEmptyLine(emptyText!, Mathf.Max(80f, w));
            if (hasHint) BuildHintLine(Mathf.Max(80f, w));
            _markOpen = $"<color={ToHex(ToRgba(_b._assets.MenuAccent) with { A = 1f })}><b>";
            _markClose = "</b></color>";
            LayoutRebuilder.ForceRebuildLayoutImmediate(_panel);   // full list → choose the side once
            var h = _panel.rect.height * sf;
            _up = Screen.height - anchor.Y - anchor.Height - ComboListGap * sf - h < 0f && anchor.Y - ComboListGap * sf - h >= 0f;
            _b.RegisterDismissable?.Invoke(_panel, OnTickerDismiss);   // press outside → OnTickerDismiss; also PointerOverPopup
            return true;
        }

        private RectTransform BuildComboPanel(Transform layer)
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
            _b.AddPillPanelChrome(panel.transform);
            return prt;
        }

        // The dropdown's capped scroll viewport (BuildDropdownScroll: the shared themed thin scrollbar); its height is
        // re-set to the visible row count on every filter (ApplyRowsLayout), so a short result shrinks the card.
        private Transform BuildComboScroll(float w)
        {
            var content = _b.BuildDropdownScroll(_panel!.gameObject, Mathf.Max(80f, w), _cap, _token, (PillDdItemHeight, PillDdItemGap));
            _content = content.GetComponent<RectTransform>();
            var host = content.parent.parent;   // content → Viewport → Scroll
            _scrollLe = host.GetComponent<LayoutElement>();
            _scroll = host.GetComponent<ScrollRect>();
            return content;
        }

        private void BuildRows(Transform parent, IReadOnlyList<ComboRow> rows, float w)
        {
            _rows.Clear(); _keys.Clear();
            var slot = PictureSlot(rows);   // .ComboBox.RowExtras.cs — 0 / 8 / 16 exactly as 2.36 when no row has a Picture
            var selected = SelectedIndex(rows);
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i] ?? new ComboRow("");
                var plain = ComboBoxRules.StripTags(row.Label);
                _keys.Add(row.SearchKey ?? plain);
                _rows.Add(BuildRow(parent, row, i, i == selected, (slot, w)));
                _rows[i].Value = row.Value ?? plain;
            }
        }

        // Pick: the plugin's Selected(); TypeOrPick: the row whose value equals the field's value.
        private int SelectedIndex(IReadOnlyList<ComboRow> rows)
        {
            if (Mode == ComboBoxMode.Pick) return Element.Selected?.Invoke() ?? -1;
            var v = Element.Value?.Invoke();
            if (string.IsNullOrEmpty(v)) return -1;
            for (var i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                if (r != null && string.Equals(r.Value ?? ComboBoxRules.StripTags(r.Label), v, System.StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        // One row: rounded chip (Pill dropdown item colours), a ring for the keyboard highlight, then
        // [picture slot] label (ellipsized, flexible) [right text]. Hover is ticker-driven (_registerHover), as the
        // dropdown's rows. bg.color is set AFTER AddComponent<Button>: Button.OnEnable snaps targetGraphic white.
        private RowView BuildRow(Transform parent, ComboRow row, int index, bool selected, (float Slot, float W) size)
        {
            var go = UGuiPrimitives.NewChild("DropdownItem", parent);
            var le = go.AddComponent<LayoutElement>();
            le.minWidth = le.preferredWidth = size.W; le.flexibleWidth = 0f;
            le.minHeight = le.preferredHeight = PillDdItemHeight; le.flexibleHeight = 0f;   // fixed row → exact scroll cap
            var bg = go.AddComponent<Image>();
            if (_b._assets.BubbleBg(PillDdItemRadius) is { } chip) { bg.sprite = chip; bg.type = Image.Type.Sliced; }
            bg.raycastTarget = true;
            var btn = go.AddComponent<Button>(); btn.targetGraphic = bg; btn.transition = Selectable.Transition.None;
            DisableKeyboardNav(btn);
            var a = _b._assets;
            var v = new RowView
            {
                Go = go, Bg = bg, Raw = row.Label ?? "",
                Rest = selected ? WithAlpha(a.MenuAccent, 0.28f) : Color.clear,
                Hover = selected ? WithAlpha(a.MenuAccent, 0.36f) : WithAlpha(a.MenuText, 0.08f),
            };
            bg.color = v.Rest;
            v.Ring = AddRowRing(go.transform);
            btn.onClick.AddListener((UnityAction)(() => { OnRowClicked(index); ClearSelectionAfterClick(); }));
            _b._registerHover?.Invoke(go.GetComponent<RectTransform>(), on => { v.Hovered = on; Paint(v); });
            var hlg = go.AddComponent<HorizontalLayoutGroup>();
            // An action button sits 2 px from the row's right edge (its round shape inside the rounded row), not 8.
            hlg.padding = new RectOffset(8, row.OnAction != null ? 2 : 8, 0, 0); hlg.spacing = 6f;
            hlg.childControlWidth = true; hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false; hlg.childForceExpandHeight = false;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            if (row.Picture != null && size.Slot > 0f) BuildRowPicture(go.transform, row, v, size.Slot);   // .RowExtras.cs
            else if (size.Slot > 0f) BuildPicture(go.transform, row, size.Slot);
            v.Label = ComboLabel.Create(_b, go.transform, new ComboLabelSpec(v.Raw, _b.Scaled(PillDdFontSize), a.MenuText) { Bold = selected });
            v.Label.Flexible();
            if (!string.IsNullOrEmpty(row.Tag)) BuildRowTag(go.transform, row);
            if (!string.IsNullOrEmpty(row.RightText))
                ComboLabel.Create(_b, go.transform, new ComboLabelSpec(row.RightText!, _b.Scaled(ComboHintFont), a.MenuMuted) { Ellipsis = false }).Rigid();
            if (row.OnAction is { } act) BuildRowAction(go.transform, row.ActionGlyph, act);
            return v;
        }

        private Image AddRowRing(Transform row)
        {
            var go = UGuiPrimitives.NewChild("Highlight", row);
            UGuiPrimitives.Stretch(go);
            go.AddComponent<LayoutElement>().ignoreLayout = true;
            var img = go.AddComponent<Image>();
            if (_b._assets.BubbleOutline(PillDdItemRadius) is { } edge) { img.sprite = edge; img.type = Image.Type.Sliced; }
            img.color = WithAlpha(_b._assets.MenuAccent, 0.55f);
            img.raycastTarget = false;
            img.enabled = false;
            return img;
        }

        // The constant-width picture slot: a 16 px icon (PNG, decoded once per window by reference), an 8 px filled circle
        // (the Capsule sprite — a Graphic, not a "●" glyph, which isn't trusted in TMP), or nothing (kept for alignment).
        private void BuildPicture(Transform row, ComboRow r, float slot)
        {
            var go = UGuiPrimitives.NewChild("Picture", row);
            var le = go.AddComponent<LayoutElement>();
            le.minWidth = le.preferredWidth = slot; le.minHeight = le.preferredHeight = slot;
            le.flexibleWidth = le.flexibleHeight = 0f;
            if (r.Icon is { Length: > 0 } && _b.LoadIcon(r.Icon, _token) is { } tex)
            {
                // A wider slot (another row has a 2.38 Picture): keep the icon 16 px, centred, instead of stretching it.
                var host = slot > ComboIconSize ? CentredChild(go.transform, "Icon", ComboIconSize) : go;
                var raw = host.AddComponent<RawImage>(); raw.texture = tex; raw.raycastTarget = false;
                return;
            }
            if (r.Dot is not { } dot) return;
            var dotGo = UGuiPrimitives.NewChild("Dot", go.transform);
            var rt = dotGo.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(ComboDotSize, ComboDotSize);
            var img = dotGo.AddComponent<Image>();
            if (_b._assets.Capsule != null) { img.sprite = _b._assets.Capsule; img.type = Image.Type.Sliced; }
            img.color = ToColor(dot); img.raycastTarget = false;
        }

        // "No matches": a 26 px muted italic line in place of the rows.
        private GameObject BuildEmptyLine(string text, float w)
        {
            var go = UGuiPrimitives.NewChild("ComboEmpty", _panel!);
            var le = go.AddComponent<LayoutElement>();
            le.minWidth = le.preferredWidth = w; le.minHeight = le.preferredHeight = PillDdItemHeight;
            var hlg = go.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(8, 8, 0, 0);
            hlg.childControlWidth = true; hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true; hlg.childForceExpandHeight = false;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            ComboLabel.Create(_b, go.transform, new ComboLabelSpec(text, _b.Scaled(PillDdFontSize), _b._assets.MenuMuted) { Italic = true }).Flexible();
            return go;
        }

        // Hint under the list: a 1 px Neutral divider on its top edge, then a muted 12 px line (text swaps with the highlight).
        private void BuildHintLine(float w)
        {
            _hint = UGuiPrimitives.NewChild("ComboHint", _panel!);
            var le = _hint.AddComponent<LayoutElement>(); le.minWidth = le.preferredWidth = w;
            var vlg = _hint.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 5, 2);
            vlg.childControlWidth = true; vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true; vlg.childForceExpandHeight = false;
            var div = UGuiPrimitives.NewChild("Divider", _hint.transform);
            div.AddComponent<LayoutElement>().ignoreLayout = true;
            var drt = div.GetComponent<RectTransform>();
            drt.anchorMin = new Vector2(0f, 1f); drt.anchorMax = new Vector2(1f, 1f); drt.pivot = new Vector2(0.5f, 1f);
            drt.sizeDelta = new Vector2(0f, 1f); drt.anchoredPosition = Vector2.zero;
            var img = div.AddComponent<Image>(); img.color = ToColor(_b.PillNeutral()); img.raycastTarget = false;
            _hintLabel = ComboLabel.Create(_b, _hint.transform, new ComboLabelSpec(_hintTyped ?? _hintHighlighted ?? "", _b.Scaled(ComboHintFont), _b._assets.MenuMuted));
        }

        private bool PointerOverPanel()
            => _panel != null && _panel.gameObject.activeInHierarchy
               && RectTransformUtility.RectangleContainsScreenPoint(_panel, Input.mousePosition, null);

        private void ForgetPopup()
        {
            _layer = null; _panel = null; _content = null; _scroll = null; _scrollLe = null;
            _empty = null; _hint = null; _hintLabel = null;
            _rows.Clear(); _keys.Clear(); _filtered.Clear(); _pics.Clear();
            _highlight = -1;
        }

        // Place the card under (or, decided at open, over) the field: x clamped to the screen, ComboListGap away.
        // Overlay canvas: RectTransform.position is screen px, Y up (as PositionDropdown).
        private void PositionPanel()
        {
            if (_panel == null || _layer == null) return;
            var sf = Mathf.Max(0.01f, _layer.GetComponent<Canvas>().scaleFactor);
            var size = _panel.rect.size * sf;
            var left = Mathf.Clamp(_anchor.X, 0f, Mathf.Max(0f, Screen.width - size.x));
            var gap = ComboListGap * sf;
            _panel.pivot = _up ? Vector2.zero : new Vector2(0f, 1f);
            var y = _up ? Screen.height - _anchor.Y + gap : Screen.height - _anchor.Y - _anchor.Height - gap;
            _panel.position = new Vector3(left, y, 0f);
        }
    }
}
