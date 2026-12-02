using System;
using System.Collections.Generic;
using Stellar.Abstractions.Domain;

namespace Stellar.Abstractions.Services;

/// <summary>How a <see cref="ComboBoxElement"/> treats what the user types. Since framework 2.36.0.</summary>
public enum ComboBoxMode
{
    /// <summary>Search a list: the value must be one of the rows. Closed it looks like a house pill dropdown (bold
    /// caption + ▾); a click turns the pill into a search field in place with the list under it. Typing filters the
    /// list, the TOP match is highlighted at once (so typing + Enter picks it), ↑/↓ move the highlight, Enter or a
    /// click picks (<see cref="ComboBoxElement.OnPick"/>), Esc or a click elsewhere closes and changes nothing.</summary>
    Pick = 0,

    /// <summary>Free text with suggestions: closed it is a normal text field showing <see cref="ComboBoxElement.Value"/>
    /// plus a small round ▾ button. Typing opens the matching suggestions, ▾ (or ↓) opens all of them. Nothing is
    /// highlighted until ↑/↓, so Enter keeps the typed text; with a highlight Enter uses that suggestion. Enter, a
    /// picked suggestion or a click elsewhere commits (<see cref="ComboBoxElement.OnCommit"/>); Esc restores the old
    /// value.</summary>
    TypeOrPick = 1,
}

/// <summary>One row of a <see cref="ComboBoxElement"/> list. Since framework 2.36.0.</summary>
/// <param name="Label">The row text. TMP rich text is allowed (e.g. a muted <c>&lt;color=#…&gt;· NPC&lt;/color&gt;</c>
/// part); the PLUGIN escapes any user-supplied text (wrap it in <c>&lt;noparse&gt;…&lt;/noparse&gt;</c>). The part that
/// matches the search is drawn in the theme accent, bold.</param>
public sealed record ComboRow(string Label)
{
    /// <summary>Text the search matches against (case-insensitive "contains"). <c>null</c> = <see cref="Label"/> without
    /// its rich-text tags. The accent highlight is only drawn where the search also appears in the label.</summary>
    public string? SearchKey { get; init; }

    /// <summary>Optional short muted text at the right edge of the row (e.g. a distance "4 m"). Plain text.</summary>
    public string? RightText { get; init; }

    /// <summary>Optional small picture at the left of the row: PNG bytes drawn 16×16. Return the SAME array every time for
    /// the same picture (decoded once per window, keyed by the array). Wins over <see cref="Dot"/>.</summary>
    public byte[]? Icon { get; init; }

    /// <summary>Optional small filled circle (8 px) at the left of the row, in this colour (e.g. "has a light"). The
    /// framework keeps one constant-width picture slot on every row when ANY row has an <see cref="Icon"/> or a dot, so
    /// labels stay aligned; with neither, no slot is drawn.</summary>
    public ColorRgba? Dot { get; init; }

    /// <summary><see cref="ComboBoxMode.TypeOrPick"/>: the text committed when this suggestion is chosen. <c>null</c> =
    /// <see cref="Label"/> without its rich-text tags. Ignored by <see cref="ComboBoxMode.Pick"/>.</summary>
    public string? Value { get; init; }

    /// <summary>Optional runtime picture at the left of the row (e.g. a player portrait): a game <c>Texture</c> or
    /// <c>Sprite</c> object plus its atlas region — the same shape as <c>ISummonSearch.Portrait</c> /
    /// <c>ISummoned.Portrait</c>, so <c>Picture = summoned.Portrait</c> works as is. Polled about 10 times a second, only
    /// while the list is open and the row is shown; return the same object while it doesn't change (cheap). Drawn
    /// <see cref="PictureSize"/> px square, cropped to a centred square and clipped to rounded corners; a neutral tile
    /// shows while it returns null. Wins over <see cref="Icon"/> and <see cref="Dot"/>. Since framework 2.38.0.</summary>
    public ComboPictureSource? Picture { get; init; }

    /// <summary>With <see cref="Picture"/>: the neutral tile pulses while the picture returns null (it is still loading).
    /// False = a still tile (no picture). Since framework 2.38.0.</summary>
    public bool PictureLoading { get; init; }

    /// <summary>Size in px of <see cref="Picture"/> (clamped to 12–24 so it fits the 26 px row); corner radius = a quarter
    /// of it. The picture slot is as wide as the largest picture of the list, so labels stay aligned. Default 20. Since
    /// framework 2.38.0.</summary>
    public int PictureSize { get; init; } = 20;

    /// <summary>Optional short tag drawn as a small rounded chip after the label (e.g. "SUMMONED"), in
    /// <see cref="TagColor"/>. Plain text. Since framework 2.38.0.</summary>
    public string? Tag { get; init; }

    /// <summary>The <see cref="Tag"/> chip's colour: bold text in it on a faint wash of it. <c>null</c> = the theme
    /// accent. Since framework 2.38.0.</summary>
    public ColorRgba? TagColor { get; init; }

    /// <summary>Optional action of this row (e.g. "remove"): a round 22 px icon button at the row's right end. Clicking it
    /// runs this — it does NOT pick the row and does NOT close the list; the list then re-reads
    /// <see cref="ComboBoxElement.Rows"/> (keeping the typed filter, highlight and scroll), so a removed row disappears.
    /// Hover = the house remove wash (red). Mouse only (no key). Since framework 2.38.0.</summary>
    public Action? OnAction { get; init; }

    /// <summary>The <see cref="OnAction"/> button's glyph; <c>null</c> = a drawn ✕ (a vector cross, no font glyph risk).
    /// Any other text is drawn as plain regular text. Since framework 2.38.0.</summary>
    public string? ActionGlyph { get; init; }
}

/// <summary>A <see cref="ComboRow.Picture"/> source: the picture as a game <c>Texture</c> (or <c>Sprite</c>) object and the
/// region of it to draw (whole texture = <c>(0, 0, 1, 1)</c>; ignored for a Sprite, which carries its own); null = not
/// (yet) available. Since framework 2.38.0.</summary>
/// <param name="uv">The texture region to draw.</param>
public delegate object? ComboPictureSource(out UvRect uv);

/// <summary>A list you can search by typing (<see cref="ComboBoxMode.Pick"/>), or a text field with suggestions
/// (<see cref="ComboBoxMode.TypeOrPick"/>) — one element, two modes, in the house style (28 px, theme-live colours).
/// The list is a rounded floating card above every window (the same pop-up as the Pill <see cref="DropdownElement"/>):
/// 26 px rows, the selected row accent-washed and bold, the keyboard highlight a hover wash with a thin accent ring,
/// scrolling after <see cref="MaxVisibleRows"/> rows, opening upward when there is no room below.
/// <para><b>Rows</b> (<see cref="Rows"/>) are read ONCE when the list opens and keep that order while it is open; indices
/// passed to <see cref="OnPick"/> index that snapshot (= the list <see cref="Rows"/> returned). Filtering runs only on a
/// keystroke (case-insensitive ordinal "contains"), never per frame.</para>
/// <para><b>Keys</b> while the list is open: ↑/↓ move the highlight (clamped; in TypeOrPick ↑ from the first row clears
/// it), Enter confirms, Esc closes and keeps the previous value. Typing never reaches the game (the same keyboard
/// suppression as every focused mod text field), and an Esc that closes the list does not also close a pop-up window or
/// cancel a confirm.</para>
/// <para>No text is built in: <see cref="Placeholder"/>, <see cref="EmptyText"/> and the hints come from the plugin
/// (null = not shown). Window surfaces only. Add later options as <c>init</c> properties, never new positional
/// parameters (binary compatibility). Since framework 2.36.0.</para></summary>
/// <param name="Mode">Pick (value must be a row) or TypeOrPick (free text + suggestions).</param>
/// <param name="Rows">The list rows, read when the list opens.</param>
/// <param name="Width">Preferred (and minimum) width in px of the closed control (the pill or the field); Pick: 0 = hug the caption.
/// Like the Pill <see cref="DropdownElement"/>, a parent that stretches its child — a <c>CellElement(Weight: n)</c> or a column —
/// widens the pill / field (with its ▾) to fill it; a row never stretches it.</param>
public sealed record ComboBoxElement(ComboBoxMode Mode, Func<IReadOnlyList<ComboRow>> Rows, float Width = 180f) : HudElement
{
    /// <summary><see cref="ComboBoxMode.Pick"/>: the closed pill's caption, polled every refresh. Separate from the rows,
    /// so the pill can say "Player A · player" while the rows carry their own labels. Rich text allowed (a muted
    /// <c>&lt;color&gt;</c> span). <c>null</c> = an empty pill, so always set it in Pick mode.</summary>
    public Func<string>? Caption { get; init; }

    /// <summary><see cref="ComboBoxMode.Pick"/>: draw <see cref="Caption"/> as a prompt ("Pick someone to hide") — muted,
    /// regular weight, at the left of the pill with the ▾ at its right edge — instead of the bold centred value. Fixed at
    /// build. The caption and ▾ span <see cref="Width"/>, so give the full width you want (a stretching parent widens the
    /// pill's fill, not that span). Default false. Since framework 2.37.0.</summary>
    public bool CaptionIsPlaceholder { get; init; }

    /// <summary><see cref="ComboBoxMode.Pick"/>: index of the current row in <see cref="Rows"/> (drawn selected), read when
    /// the list opens; -1 or null = none. TypeOrPick marks the row whose value equals <see cref="Value"/> instead.</summary>
    public Func<int>? Selected { get; init; }

    /// <summary><see cref="ComboBoxMode.Pick"/>: called with the picked row's index into the snapshot of
    /// <see cref="Rows"/> taken when the list opened.</summary>
    public Action<int>? OnPick { get; init; }

    /// <summary><see cref="ComboBoxMode.TypeOrPick"/>: the current value shown in the field, polled every refresh (an
    /// external change re-seeds the field; after a commit the field re-syncs to it, so a rejected value reverts).</summary>
    public Func<string>? Value { get; init; }

    /// <summary><see cref="ComboBoxMode.TypeOrPick"/>: called with the committed text — the typed text (Enter with no
    /// highlight, or a click elsewhere after editing) or the chosen suggestion's <see cref="ComboRow.Value"/>.</summary>
    public Action<string>? OnCommit { get; init; }

    /// <summary>Dimmed italic hint inside the field while it is empty (Pick: shown as soon as the list opens). Read when
    /// it opens (Pick) / polled every refresh (TypeOrPick). <c>null</c> = none.</summary>
    public Func<string>? Placeholder { get; init; }

    /// <summary>Muted italic line shown instead of the rows when nothing matches (e.g. "No matches"). Read when the list
    /// opens. <c>null</c> = nothing is shown (in Pick, Enter then does nothing).</summary>
    public Func<string>? EmptyText { get; init; }

    /// <summary>Optional muted hint under the list while NO row is highlighted (TypeOrPick: e.g. "Enter keeps what you
    /// typed"). Read when the list opens. <c>null</c> = no hint line.</summary>
    public Func<string>? HintTyped { get; init; }

    /// <summary>Optional muted hint under the list while a row IS highlighted (e.g. "Enter uses the highlighted folder").
    /// Read when the list opens. <c>null</c> = no hint line.</summary>
    public Func<string>? HintHighlighted { get; init; }

    /// <summary>Rows shown before the list scrolls (the highlighted row is kept scrolled into view). Default 8; 0 = never
    /// scroll.</summary>
    public int MaxVisibleRows { get; init; } = 8;

    /// <summary>Width in px of the floating list. 0 (default) = the closed control's actual rendered width (a stretched pill /
    /// field included).</summary>
    public float ListWidth { get; init; }

    /// <summary>Polled every refresh; <c>false</c> = disabled: the recessed look, no opening, and (TypeOrPick) a read-only
    /// field. <c>null</c> = always enabled.</summary>
    public Func<bool>? Enabled { get; init; }
}
