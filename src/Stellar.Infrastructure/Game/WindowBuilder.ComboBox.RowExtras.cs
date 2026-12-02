using System;
using System.Collections.Generic;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Stellar.Infrastructure.Game;

// ComboRow extras (framework 2.38.0), all opt-in: a row that sets none of Picture / Tag / OnAction builds exactly the 2.36
// row (same GameObjects, same padding, same slot width). Pure parts (slot, crop, pulse, ✕ coverage, scroll keep) are in
// ComboRowRules.cs.
//  • Picture — a runtime texture (a player portrait) in a rounded tile. The tile Image is both the neutral placeholder and
//    the stencil Mask that rounds the picture (showMaskGraphic on: one Graphic does both). Polled at ≤ 10 Hz from the
//    combo's own per-frame tick, only while the list is open and only for shown rows; a changed object/uv is the only
//    write. A loading tile breathes through CanvasRenderer.SetAlpha (no mesh rebuild), on the same 10 Hz step.
//  • Tag — a small rounded chip (18 px, faint wash of its colour, bold text in it) after the label.
//  • Action — a round 22 px button at the row end. Its press lands on ITS Button (the topmost raycast hit), so the row's own
//    Button never sees the click: no pick. The list stays open and re-reads Rows() (the action usually removed something),
//    keeping the filter, the highlight, the side it opened on and the scroll. Hover is ticker-driven (_registerHover → the
//    gated hover scan, popup modality + FrontWindowBlocks), as every row's. The ✕ is a baked anti-aliased texture
//    (no font glyph: "✕" is untrusted in the TMP faces).
internal sealed partial class WindowBuilder
{
    private const float ComboActionSize = 22f;      // round button in the 26 px row (2 px each side)
    private const float ComboCrossSize = 10f;       // drawn ✕ inside it
    private const int   ComboCrossTex = 20;         // ✕ baked at 2× for a clean bilinear minify
    private const int   ComboTagHeight = 18;
    private const float ComboPicturePoll = 0.1f;    // s — the ≤ 10 Hz rule (Plugin-Performance-Rules.md)
    private static readonly Color ComboRemoveWash = new(1f, 0x4d / 255f, 0x4f / 255f, 0.22f);   // house "remove hover"
    private static readonly Color ComboRemoveGlyph = new(1f, 0x8a / 255f, 0x8b / 255f, 1f);
    private static Texture2D? s_comboCross;

    private sealed partial class ComboBox
    {
        private sealed class PictureView
        {
            public RowView Row = null!;
            public ComboPictureSource Src = null!;
            public Image Tile = null!;
            public RawImage Raw = null!;
            public bool Loading, Shown;
            public object? Last;
            public UvRect LastUv;
        }

        private readonly List<PictureView> _pics = new();
        private float _picAt;

        // The constant-width slot (2.36 semantics when nothing has a Picture).
        private static float PictureSlot(IReadOnlyList<ComboRow> rows)
        {
            bool icon = false, dot = false;
            var pic = 0;
            for (var i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                if (r == null) continue;
                if (r.Picture != null) pic = Math.Max(pic, ComboRowRules.PictureSize(r.PictureSize));
                else if (r.Icon is { Length: > 0 }) icon = true;
                else if (r.Dot != null) dot = true;
            }
            return ComboRowRules.Slot(icon, dot, pic);
        }

        private static GameObject CentredChild(Transform parent, string name, float size)
        {
            var go = UGuiPrimitives.NewChild(name, parent);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(size, size);
            return go;
        }

        private void BuildRowPicture(Transform row, ComboRow r, RowView v, float slot)
        {
            var go = UGuiPrimitives.NewChild("Picture", row);
            var le = go.AddComponent<LayoutElement>();
            le.minWidth = le.preferredWidth = slot; le.minHeight = le.preferredHeight = slot;
            le.flexibleWidth = le.flexibleHeight = 0f;
            var size = ComboRowRules.PictureSize(r.PictureSize);
            var tileGo = CentredChild(go.transform, "Tile", size);
            var tile = tileGo.AddComponent<Image>();
            if (_b._assets.BubbleBg(ComboRowRules.PictureRadius(size)) is { } round) { tile.sprite = round; tile.type = Image.Type.Sliced; }
            tile.color = ToColor(_b.PillNeutral()); tile.raycastTarget = false;
            tileGo.AddComponent<Mask>().showMaskGraphic = true;   // placeholder AND the rounded clip of the picture
            var rawGo = UGuiPrimitives.NewChild("Image", tileGo.transform);
            UGuiPrimitives.Stretch(rawGo);
            var raw = rawGo.AddComponent<RawImage>(); raw.raycastTarget = false; raw.enabled = false;
            var p = new PictureView { Row = v, Src = r.Picture!, Tile = tile, Raw = raw, Loading = r.PictureLoading };
            _pics.Add(p);
            PollPicture(p);   // an already-cached portrait shows on the first frame, not 100 ms later
        }

        // Combo per-frame tick while open (.ComboBox.Session.cs AfterTick): ≤ 10 Hz, shown rows only.
        private void TickPictures()
        {
            var now = Time.unscaledTime;
            if (now < _picAt) return;
            _picAt = now + ComboPicturePoll;
            var pulse = ComboRowRules.PulseAlpha(now);
            for (var i = 0; i < _pics.Count; i++)
            {
                var p = _pics[i];
                if (!p.Row.Visible || p.Tile == null) continue;
                PollPicture(p);
                if (!p.Shown && p.Loading) p.Tile.canvasRenderer.SetAlpha(pulse);
            }
        }

        private static void PollPicture(PictureView p)
        {
            object? obj;
            UvRect uv;
            try { obj = p.Src(out uv); }
            catch { obj = null; uv = default; }   // a throwing plugin source reads as "no picture", never breaks the list
            if (obj is UnityEngine.Object uo && uo == null) obj = null;   // destroyed behind the plugin's cache
            if (ReferenceEquals(obj, p.Last) && (obj == null || uv.Equals(p.LastUv))) return;
            p.Last = obj; p.LastUv = uv;
            ShowPicture(p, obj, uv);
        }

        // Texture + uv, or a Sprite (its own rect); cropped to the centred square, stretched over the tile.
        private static void ShowPicture(PictureView p, object? obj, UvRect uv)
        {
            var t = obj as Texture;
            if (t == null && obj is Sprite s && s != null && s.texture != null)
            {
                t = s.texture;
                Rect px;
                try { px = s.textureRect; } catch { px = s.rect; }   // textureRect throws for a tight-packed sprite
                uv = new UvRect(px.x / t.width, px.y / t.height, px.width / t.width, px.height / t.height);
            }
            p.Shown = t != null;
            p.Raw.texture = t;
            p.Raw.enabled = p.Shown;
            if (p.Shown)
            {
                var c = ComboRowRules.CoverSquare(uv, t!.width, t.height);
                p.Raw.uvRect = new Rect(c.X, c.Y, c.W, c.H);
            }
            p.Tile.canvasRenderer.SetAlpha(1f);   // a still tile (no picture) or under the picture
        }

        private void BuildRowTag(Transform row, ComboRow r)
        {
            var color = r.TagColor is { } c ? ToColor(c) with { a = 1f } : _b._assets.MenuAccent;
            var go = UGuiPrimitives.NewChild("Tag", row);
            var img = go.AddComponent<Image>();
            if (_b._assets.BubbleBg(ComboTagHeight / 2 - 1) is { } chip) { img.sprite = chip; img.type = Image.Type.Sliced; }
            img.color = WithAlpha(color, 0.18f); img.raycastTarget = false;
            var hlg = go.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(7, 7, 0, 0);
            hlg.childControlWidth = true; hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false; hlg.childForceExpandHeight = false;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            var le = go.AddComponent<LayoutElement>();   // width stays the group's (label + padding); height fixed
            le.minHeight = le.preferredHeight = ComboTagHeight; le.flexibleWidth = le.flexibleHeight = 0f;
            ComboLabel.Create(_b, go.transform, new ComboLabelSpec(r.Tag!, _b.Scaled(11), color) { Bold = true, Ellipsis = false }).Rigid();
        }

        // Round icon button: transparent at rest with a muted glyph; hover = the house remove wash + light-red glyph.
        // bg.color is set AFTER AddComponent<Button> (Button.OnEnable snaps targetGraphic white).
        private void BuildRowAction(Transform row, string? glyphText, Action act)
        {
            var go = UGuiPrimitives.NewChild("RowAction", row);
            var le = go.AddComponent<LayoutElement>();
            le.minWidth = le.preferredWidth = ComboActionSize; le.minHeight = le.preferredHeight = ComboActionSize;
            le.flexibleWidth = le.flexibleHeight = 0f;
            var bg = go.AddComponent<Image>();
            if (_b._assets.BubbleBg((int)(ComboActionSize / 2f) - 1) is { } round) { bg.sprite = round; bg.type = Image.Type.Sliced; }
            bg.raycastTarget = true;   // a clear Image still takes the raycast (no alpha hit threshold)
            var btn = go.AddComponent<Button>(); btn.targetGraphic = bg; btn.transition = Selectable.Transition.None;
            DisableKeyboardNav(btn);
            bg.color = Color.clear;
            var tint = BuildActionGlyph(go.transform, glyphText);
            tint(_b._assets.MenuMuted);
            var muted = _b._assets.MenuMuted;
            _b._registerHover?.Invoke(go.GetComponent<RectTransform>(), on =>
            {
                if (bg == null) return;
                bg.color = on ? ComboRemoveWash : Color.clear;
                tint(on ? ComboRemoveGlyph : muted);
            });
            btn.onClick.AddListener((UnityAction)(() => { OnRowAction(act); ClearSelectionAfterClick(); }));
        }

        // The glyph inside the action button; returns its tint setter.
        private Action<Color> BuildActionGlyph(Transform button, string? text)
        {
            if (!string.IsNullOrEmpty(text))
            {
                var holder = CentredChild(button, "Glyph", ComboActionSize);
                var hlg = holder.AddComponent<HorizontalLayoutGroup>();
                hlg.childControlWidth = true; hlg.childControlHeight = true; hlg.childAlignment = TextAnchor.MiddleCenter;
                var label = ComboLabel.Create(_b, holder.transform, new ComboLabelSpec(text!, _b.Scaled(PillDdFontSize), _b._assets.MenuMuted) { Ellipsis = false });
                return c => label.SetColor(c);
            }
            var raw = CentredChild(button, "Cross", ComboCrossSize).AddComponent<RawImage>();
            raw.texture = CrossTexture(); raw.raycastTarget = false;
            return c => { if (raw != null) raw.color = c; };
        }

        // White ✕ with anti-aliased alpha, baked once per session (HideAndDontSave; re-baked if Unity destroyed it).
        private static Texture2D CrossTexture()
        {
            if (s_comboCross != null) return s_comboCross;
            var tex = new Texture2D(ComboCrossTex, ComboCrossTex, TextureFormat.RGBA32, false)
                { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[ComboCrossTex * ComboCrossTex];
            for (var y = 0; y < ComboCrossTex; y++)
                for (var x = 0; x < ComboCrossTex; x++)
                    px[y * ComboCrossTex + x] = new Color32(255, 255, 255,
                        (byte)Mathf.RoundToInt(255f * ComboRowRules.CrossCoverage(x + 0.5f, y + 0.5f, ComboCrossTex, 3f)));
            tex.SetPixels32(px);
            tex.Apply(false);
            s_comboCross = tex;
            return tex;
        }

        // A row action ran: keep the list open and re-read Rows() (the action usually removed or changed a row).
        private void OnRowAction(Action act)
        {
            if (!_open) return;
            try { act(); }
            catch (Exception ex) { DropdownPickThrewDiag(ex); }   // never let a plugin callback break the overlay
            if (_open && _b._openDropdownLayer == Layer && Layer != null) RereadRows();   // the action may have closed us
        }

        private void RereadRows()
        {
            var scroll = _content != null ? _content.anchoredPosition.y : 0f;
            var highlight = _highlight;
            var up = _up;
            ForgetPopup();   // the old layer is still the builder's open pop-up: BuildPopup's CloseDropdown destroys it
            if (!BuildPopup(_anchor)) { _b.CloseDropdown(); ResetClosed(); return; }
            _up = up;        // the side chosen at open: the card must not jump while it changes
            _highlight = highlight;
            ApplyFilter(resetHighlight: false);   // keeps the typed filter; the highlight is clamped to the new count
            if (_content == null || _scrollLe == null || scroll <= 0f) return;
            var keep = ComboRowRules.KeepScroll(scroll, _content.rect.height, _scrollLe.preferredHeight);
            _content.anchoredPosition = new Vector2(_content.anchoredPosition.x, keep);
        }
    }
}
