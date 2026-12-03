using System;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using UnityEngine;
using UnityEngine.UI;

namespace Stellar.Infrastructure.Game;

// MeterRowElement.ReserveNameBadge (framework 2.39.0) — the opt-in "name-side badge": a fixed square slot right after the
// player name on EVERY row, holding MeterRowData.NameBadge (e.g. CombatMeter's Season-4 teammate head mark) or nothing.
// The slot is a layout cell (LayoutElement min = preferred = the slot edge) that stays laid out whether or not the row has a
// badge, so the text after the name never shifts as badges come and go; only the image inside is switched.
//   • Not opted in (ReserveNameBadge null, the default): nothing is built — the row is byte-identical to 2.38.
//   • Opted in: the cell is built once; ReserveNameBadge() is polled with the row's refresh and only a flip toggles the cell
//     (one relayout of the top line). A badge change writes the RawImage's texture / uv and the image size — no relayout,
//     no row rebuild. An idle row does a delegate call + two reference / struct compares per poll, no allocation.
//   • Placement: right after the name, before the class / spec labels. A Thai name twin is inserted at name + 1 later
//     (ThaiTmpTwin), which pushes the badge one further — still right after the drawn name. The Rounded top-line fit counts
//     the cell like every other laid-out child (OthersWidth), so a long name is cut to make room for it.
internal sealed partial class WindowBuilder
{
    // The row's build-time opt-ins, in order: the Rounded skin (+ Density, .MeterRow.Rounded.cs / .MeterRow.Density.cs), then
    // the badge slot — after the skin so the slot is sized for the row's density. Each is a no-op when not opted in.
    private void ApplyMeterRowOptIns(MeterRowBinding b, GameObject row, WindowToken token, MeterRowElement el)
    {
        if (el.Style == MeterRowStyle.Rounded) ApplyRoundedMeterSkin(b, row, token, el);
        BuildNameBadge(b, el);
    }

    private void BuildNameBadge(MeterRowBinding b, MeterRowElement el)
    {
        if (el.ReserveNameBadge == null || b.TopLine == null || b.Name == null) return;
        var style = el.Style;
        float edge = MeterNameBadgeRules.SlotSize(style, style == MeterRowStyle.Rounded ? el.Density : MeterRowDensity.Normal);

        var cell = UGuiPrimitives.NewChild("NameBadge", b.TopLine);
        cell.transform.SetSiblingIndex(b.Name.transform.GetSiblingIndex() + 1);
        UGuiPrimitives.SetPreferred(cell, edge, edge);
        var le = cell.GetComponent<LayoutElement>();
        if (le != null) { le.minWidth = edge; le.minHeight = edge; }   // the slot never squeezes under a narrow line

        // Centre-anchored image child (like the crest) so a non-square atlas cell letterboxes inside the square slot.
        var imgGo = UGuiPrimitives.NewChild("Img", cell.transform);
        var rt = imgGo.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(edge, edge);
        var img = imgGo.AddComponent<RawImage>(); img.raycastTarget = false; img.enabled = false;

        cell.SetActive(false);   // the first poll shows it when ReserveNameBadge() says so
        b.NameBadgeGo = cell; b.NameBadgeImg = img; b.NameBadgeBox = edge; b.ReserveNameBadge = el.ReserveNameBadge;
    }

    internal sealed partial class MeterRowBinding
    {
        public GameObject? NameBadgeGo;            // the reserved slot cell (null = row not opted in)
        public RawImage? NameBadgeImg;
        public float NameBadgeBox;
        public Func<bool>? ReserveNameBadge;
        private int _lastBadgeSlot = -1;
        private object? _lastBadgeTex;
        private bool _badgeResolved;
        private UvRect _lastBadgeUv;

        private void ApplyNameBadge(in MeterRowData d)
        {
            if (NameBadgeGo == null || NameBadgeImg == null) return;
            int slot = MeterNameBadgeRules.Reserved(ReserveNameBadge) ? 1 : 0;
            if (slot != _lastBadgeSlot) { NameBadgeGo.SetActive(slot == 1); _lastBadgeSlot = slot; }
            if (slot == 0) return;

            bool texChanged = !_badgeResolved || !ReferenceEquals(d.NameBadge, _lastBadgeTex);
            if (texChanged)
            {
                _lastBadgeTex = d.NameBadge; _badgeResolved = true;
                var tex = d.NameBadge as Texture;   // contract: a UnityEngine.Texture2D; anything else renders nothing
                NameBadgeImg.texture = tex;
                NameBadgeImg.enabled = tex != null;
            }
            var uv = MeterNameBadgeRules.EffectiveUv(d.NameBadgeUv);
            if (!texChanged && uv.Equals(_lastBadgeUv)) return;
            _lastBadgeUv = uv;
            NameBadgeImg.uvRect = new UnityEngine.Rect(uv.X, uv.Y, uv.W, uv.H);
            var t = NameBadgeImg.texture;   // size reads only on a change (native calls)
            if (t != null) NameBadgeImg.rectTransform.sizeDelta = AspectFit(NameBadgeBox, uv.W * t.width, uv.H * t.height);
        }
    }
}

/// <summary>Pure rules for <see cref="MeterRowElement.ReserveNameBadge"/> (no Unity → unit-testable): the slot edge per row
/// size, the guarded opt-in poll and the badge's effective atlas region.</summary>
internal static class MeterNameBadgeRules
{
    /// <summary>Slot edge in px: 18 on a Normal (48 px) row, Classic included; 16 on Compact (24 px, the crest's size);
    /// 14 on Mini (17 px).</summary>
    public const float NormalSlot = 18f, CompactSlot = 16f, MiniSlot = 14f;

    public static float SlotSize(MeterRowStyle style, MeterRowDensity density)
        => style != MeterRowStyle.Rounded ? NormalSlot
         : density == MeterRowDensity.Compact ? CompactSlot
         : density == MeterRowDensity.Mini ? MiniSlot : NormalSlot;

    /// <summary>The plugin's opt-in poll. Null = not opted in; a throw = not reserved (the row renders as without the slot).</summary>
    public static bool Reserved(Func<bool>? reserve)
    {
        if (reserve == null) return false;
        try { return reserve(); }
        catch { return false; }
    }

    /// <summary><c>default</c> (or any empty region) = the whole texture, so a standalone PNG needs no uv.</summary>
    public static UvRect EffectiveUv(UvRect uv) => uv.W > 0f && uv.H > 0f ? uv : new UvRect(0f, 0f, 1f, 1f);
}
