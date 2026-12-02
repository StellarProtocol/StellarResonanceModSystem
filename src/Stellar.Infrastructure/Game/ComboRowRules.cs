using System;
using Stellar.Abstractions.Domain;

namespace Stellar.Infrastructure.Game;

/// <summary>The Unity-free half of the 2.38.0 combo row extras (<c>ComboRow.Picture</c> / <c>Tag</c> / <c>OnAction</c>; the
/// uGUI side is WindowBuilder.ComboBox.RowExtras.cs): the picture slot width, size + corner radius, the centred-square crop,
/// the loading pulse and the scroll kept across a re-read after a row action. Pure — unit-tested.</summary>
internal static class ComboRowRules
{
    public const int MinPicture = 12, MaxPicture = 24;   // the row is 26 px: a picture never touches its edges
    public const float IconSize = 16f, DotSize = 8f;     // the 2.36.0 Icon / Dot sizes (unchanged)
    public const float PulsePeriod = 1.4f;               // seconds per loading-tile pulse

    /// <summary>A row picture's drawn size: <paramref name="size"/> clamped to <see cref="MinPicture"/>–<see cref="MaxPicture"/>.</summary>
    public static int PictureSize(int size) => Math.Clamp(size, MinPicture, MaxPicture);

    /// <summary>A picture's corner radius: a quarter of its size (20 → 5, the summon window's 36 / 8 scaled).</summary>
    public static int PictureRadius(int size) => (int)MathF.Round(PictureSize(size) / 4f);

    /// <summary>The constant-width picture slot of every row: 0 with no picture, icon or dot anywhere (no slot — the 2.36
    /// layout, unchanged), else the widest of the largest picture, a 16 px icon and an 8 px dot.</summary>
    /// <param name="anyIcon">Some row has an Icon.</param>
    /// <param name="anyDot">Some row has a Dot.</param>
    /// <param name="maxPicture">The largest clamped PictureSize among rows with a Picture; 0 = none.</param>
    public static float Slot(bool anyIcon, bool anyDot, int maxPicture)
    {
        var slot = anyIcon ? IconSize : anyDot ? DotSize : 0f;
        return maxPicture > 0 ? Math.Max(slot, maxPicture) : slot;
    }

    /// <summary>Crops <paramref name="uv"/> (a region of a <paramref name="texW"/>×<paramref name="texH"/> texture) to its
    /// centred square, so a non-square picture fills the square box without stretching. Unknown size = unchanged.</summary>
    public static UvRect CoverSquare(UvRect uv, int texW, int texH)
    {
        var w = uv.W * texW;
        var h = uv.H * texH;
        if (w <= 0f || h <= 0f || MathF.Abs(w - h) < 0.5f) return uv;
        if (w > h)
        {
            var nw = uv.W * h / w;
            return uv with { X = uv.X + (uv.W - nw) / 2f, W = nw };
        }
        var nh = uv.H * w / h;
        return uv with { Y = uv.Y + (uv.H - nh) / 2f, H = nh };
    }

    /// <summary>The loading tile's alpha at <paramref name="time"/> seconds: a slow 0.35 ↔ 1 breathe.</summary>
    public static float PulseAlpha(float time)
    {
        var phase = time / PulsePeriod * 2f * MathF.PI;
        return 0.675f + 0.325f * MathF.Sin(phase);
    }

    /// <summary>Anti-aliased coverage (0–1) of the drawn ✕ at pixel centre (<paramref name="x"/>, <paramref name="y"/>) of
    /// a <paramref name="size"/>-px square: two corner-to-corner strokes, <paramref name="thickness"/> px wide with round
    /// caps, inset by <paramref name="thickness"/> from the edges. Baked once into a white alpha texture and tinted.</summary>
    public static float CrossCoverage(float x, float y, float size, float thickness)
    {
        var c = size / 2f;
        var h = Math.Max(0f, c - thickness);
        var d = Math.Min(DiagonalDistance(x - c, y - c, h, 1f), DiagonalDistance(x - c, y - c, h, -1f));
        return Math.Clamp(thickness / 2f + 0.5f - d, 0f, 1f);
    }

    // Distance from (px, py) to the centred diagonal segment (−h, −s·h) → (h, s·h); s = ±1 picks the diagonal.
    private static float DiagonalDistance(float px, float py, float h, float s)
    {
        float ax = -h, ay = -s * h, abx = 2f * h, aby = 2f * s * h;
        var len2 = abx * abx + aby * aby;
        var t = len2 > 0f ? Math.Clamp(((px - ax) * abx + (py - ay) * aby) / len2, 0f, 1f) : 0f;
        float dx = px - ax - t * abx, dy = py - ay - t * aby;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>The scroll offset to put back after the list was re-read: the old one, clamped to the new content
    /// (<paramref name="contentH"/> tall, <paramref name="viewportH"/> visible).</summary>
    public static float KeepScroll(float old, float contentH, float viewportH) =>
        Math.Clamp(old, 0f, Math.Max(0f, contentH - viewportH));
}
