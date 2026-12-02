namespace Stellar.Abstractions.Services;

/// <summary>
/// A fixed-size box for content that changes often — a playback time, a seek slider, a ticking counter (framework
/// 2.38.0). Normally any text or value change inside a window re-lays-out and redraws the WHOLE window; inside a live box
/// it re-lays-out and redraws only the box. The box's size never depends on its content, so a change inside it can never
/// move anything outside it.
/// <para>Size: <paramref name="Width"/> / <paramref name="Height"/> are px (canvas units), fixed at build time. A value
/// <c>&lt;= 0</c> gives that axis to the parent instead (fill the parent's width / share its leftover height) — still never
/// sized by the content. A fixed width stays fixed even directly in a <see cref="ColumnElement"/> (the box sits at the
/// left of the column's full-width slot).</para>
/// <para>Content: <paramref name="Child"/> is stretched to the box's width (a wrapping text wraps at it, a slider spans
/// it) and centred vertically at its own preferred height. Content larger than the box is clipped at the box edge
/// (<see cref="Clip"/>); for a "…" cut instead, give the text <see cref="TextElement.Ellipsize"/> (or
/// <see cref="TextElement.NoWrap"/>).</para>
/// <para>Everything works inside as usual: rows, bubbles, conditionals, sliders and buttons (clickable, hover, drag),
/// window opacity, scroll-list clipping, hiding the HUD. Use it only for the few hot readouts — each box is a separate
/// draw batch, so wrapping a whole static panel in one gains nothing and costs a draw call.</para>
/// </summary>
/// <param name="Child">The live content (a <see cref="TextElement"/>, a <see cref="SliderElement"/>, a Row of them…).</param>
/// <param name="Width">Fixed width in px; <c>&lt;= 0</c> = take the parent's width.</param>
/// <param name="Height">Fixed height in px; <c>&lt;= 0</c> = take the parent's leftover height.</param>
public sealed record LiveBoxElement(HudElement Child, float Width, float Height) : HudElement
{
    /// <summary>Clip content that is larger than the box at the box edge (default true). False = let it spill (e.g. a
    /// slider knob or a glow taller than a tight box); it still never changes the box's size.</summary>
    public bool Clip { get; init; } = true;

    /// <summary>Optional name shown in the framework's performance diagnostics (<c>[UiPerf.Queues]</c>) as
    /// <c>LiveBox:&lt;Name&gt;</c>. Null (default) = <c>&lt;window id&gt;.box&lt;n&gt;</c>.</summary>
    public string? Name { get; init; }
}
