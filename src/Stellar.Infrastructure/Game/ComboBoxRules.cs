using System;
using System.Collections.Generic;
using System.Text;
using Stellar.Abstractions.Services;

namespace Stellar.Infrastructure.Game;

/// <summary>What Enter does while a combo box list is open (<see cref="ComboBoxRules.ResolveEnter"/>).</summary>
internal enum ComboEnter
{
    /// <summary>Nothing (Pick with no match): the list stays open.</summary>
    None = 0,
    /// <summary>Pick mode: pick the highlighted row.</summary>
    PickRow = 1,
    /// <summary>TypeOrPick: commit the highlighted suggestion's value.</summary>
    CommitRow = 2,
    /// <summary>TypeOrPick: commit the typed text.</summary>
    CommitText = 3,
}

/// <summary>Why the combo's field lost keyboard focus, and so what happens to an open list
/// (<see cref="ComboBoxRules.ClassifyFocusLoss"/>).</summary>
internal enum ComboFocusLoss
{
    /// <summary>Esc: close and keep the previous value.</summary>
    Cancel = 0,
    /// <summary>A press on the list (a row, its scrollbar) or on the field / its ▾ button: keep the list open; the row
    /// click (on release) picks, otherwise the field takes focus back after the release.</summary>
    AwaitRelease = 1,
    /// <summary>Enter just deactivated the field without a result (Pick, no match): keep open, focus comes back.</summary>
    Keep = 2,
    /// <summary>A click elsewhere / the window hid: Pick cancels, TypeOrPick commits the typed text.</summary>
    ClickAway = 3,
}

/// <summary>The Unity-free half of <see cref="ComboBoxElement"/> (the uGUI side is WindowBuilder.ComboBox*.cs): rich-text
/// stripping, filtering, highlight movement, Enter / focus-loss resolution, the match highlight markup and the
/// keep-in-view scroll. Pure and allocation-light (filtering writes into a caller-owned list), so it is unit-tested.</summary>
internal static class ComboBoxRules
{
    private const string NoParseOpen = "<noparse>";
    private const string NoParseClose = "</noparse>";
    private const int MaxTagLength = 64;

    /// <summary>The label as the user sees it: TMP tags removed, <c>&lt;noparse&gt;</c> content kept literally. A '&lt;' that
    /// doesn't start a tag (TagEnd) stays, the way TMP shows it.</summary>
    public static string StripTags(string? raw)
    {
        if (string.IsNullOrEmpty(raw) || raw!.IndexOf('<') < 0) return raw ?? string.Empty;
        var sb = new StringBuilder(raw.Length);
        var noParse = false;
        for (var i = 0; i < raw.Length; i++)
        {
            var end = TagAt(raw, i, noParse, out var toggles);
            if (end < 0) { sb.Append(raw[i]); continue; }
            if (toggles) noParse = !noParse;
            i = end;
        }
        return sb.ToString();
    }

    /// <summary>Index of the '&gt;' closing a tag that starts at <paramref name="i"/>, else -1. Inside a noparse region only
    /// <c>&lt;/noparse&gt;</c> counts. A tag = '&lt;', optional '/', a letter or '#', then up to <see cref="MaxTagLength"/>
    /// characters with no '&lt;' or newline before the '&gt;'. <paramref name="togglesNoParse"/> = it opens/closes noparse.</summary>
    internal static int TagAt(string s, int i, bool inNoParse, out bool togglesNoParse)
    {
        togglesNoParse = false;
        if (s[i] != '<') return -1;
        if (inNoParse)
        {
            if (string.CompareOrdinal(s, i, NoParseClose, 0, NoParseClose.Length) != 0) return -1;
            togglesNoParse = true;
            return i + NoParseClose.Length - 1;
        }
        var j = i + 1;
        if (j < s.Length && s[j] == '/') j++;
        if (j >= s.Length || !(char.IsLetter(s[j]) || s[j] == '#')) return -1;
        for (var k = j; k < s.Length && k - i <= MaxTagLength; k++)
        {
            var c = s[k];
            if (c == '<' || c == '\n') return -1;
            if (c != '>') continue;
            togglesNoParse = string.CompareOrdinal(s, i, NoParseOpen, 0, NoParseOpen.Length) == 0;
            return k;
        }
        return -1;
    }

    /// <summary>Case-insensitive ordinal "contains"; an empty query matches everything.</summary>
    public static bool Matches(string key, string query)
        => query.Length == 0 || (key ?? string.Empty).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;

    /// <summary>Indices of <paramref name="keys"/> that match <paramref name="query"/>, in their order, into
    /// <paramref name="into"/> (cleared first; no allocation once it has grown).</summary>
    public static void Filter(IReadOnlyList<string> keys, string query, List<int> into)
    {
        into.Clear();
        query ??= string.Empty;
        for (var i = 0; i < keys.Count; i++) if (Matches(keys[i], query)) into.Add(i);
    }

    /// <summary>Highlight after the list opens or the filter changes: Pick = the first row (typing + Enter picks the top
    /// match); TypeOrPick = none (Enter keeps the typed text until ↑/↓).</summary>
    public static int InitialHighlight(ComboBoxMode mode, int count) => mode == ComboBoxMode.Pick && count > 0 ? 0 : -1;

    /// <summary>↑ (<paramref name="delta"/> &lt; 0) / ↓ (&gt; 0) over <paramref name="count"/> filtered rows, clamped at both
    /// ends. From no highlight ↓ goes to the first row and ↑ to the last. TypeOrPick: ↑ on the first row clears the
    /// highlight again (back to "Enter keeps what you typed"); Pick stays on it.</summary>
    public static int MoveHighlight(ComboBoxMode mode, int current, int delta, int count)
    {
        if (count <= 0) return -1;
        if (delta == 0) return current < count ? current : count - 1;
        if (current < 0 || current >= count) return delta > 0 ? 0 : count - 1;
        if (delta < 0 && current == 0) return mode == ComboBoxMode.TypeOrPick ? -1 : 0;
        return Math.Max(0, Math.Min(count - 1, current + Math.Sign(delta)));
    }

    /// <summary>Enter while the list is open, with <paramref name="highlight"/> an index into the filtered rows.</summary>
    public static ComboEnter ResolveEnter(ComboBoxMode mode, int highlight, int count)
    {
        var hasRow = highlight >= 0 && highlight < count;
        if (mode == ComboBoxMode.Pick) return hasRow ? ComboEnter.PickRow : ComboEnter.None;
        return hasRow ? ComboEnter.CommitRow : ComboEnter.CommitText;
    }

    /// <summary>The field lost focus while the list is open. Esc first; then a press still held over the list or the field
    /// (its ▾) waits for the release; then an Enter that is bringing focus back; anything else is a click elsewhere.</summary>
    public static ComboFocusLoss ClassifyFocusLoss(bool escape, bool mouseHeldOverListOrField, bool enterRefocusing)
    {
        if (escape) return ComboFocusLoss.Cancel;
        if (mouseHeldOverListOrField) return ComboFocusLoss.AwaitRelease;
        return enterRefocusing ? ComboFocusLoss.Keep : ComboFocusLoss.ClickAway;
    }

    /// <summary>A click elsewhere commits the typed text in TypeOrPick (like any text field's blur) and cancels in Pick.</summary>
    public static bool ClickAwayCommits(ComboBoxMode mode) => mode == ComboBoxMode.TypeOrPick;

    /// <summary>TypeOrPick: the row whose value equals <paramref name="value"/> (ignoring case) — drawn selected; -1 none.</summary>
    public static int IndexOfValue(IReadOnlyList<string> values, string? value)
    {
        if (string.IsNullOrEmpty(value)) return -1;
        for (var i = 0; i < values.Count; i++)
            if (string.Equals(values[i], value, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    /// <summary>Content scroll offset (px down from the top) that keeps row <paramref name="index"/> fully inside a viewport
    /// of <paramref name="viewportH"/>: unchanged when it already is, else the smallest move.</summary>
    public static float ScrollToKeep(int index, float rowH, float gap, float viewportH, float offset)
    {
        if (index < 0) return offset;
        var top = index * (rowH + gap);
        var bottom = top + rowH;
        if (top < offset) return top;
        if (bottom > offset + viewportH) return Math.Max(0f, bottom - viewportH);
        return Math.Max(0f, offset);
    }

    /// <summary>Wrap the FIRST case-insensitive occurrence of <paramref name="query"/> in the label's visible text with
    /// <paramref name="open"/> / <paramref name="close"/> markup. The match is found in the visible text (tags skipped) and
    /// the markup is closed before, and re-opened after, every tag inside it, so the label's own colour spans stay intact;
    /// inside a noparse region the markup steps out of it. No query / no match = <paramref name="raw"/> unchanged.</summary>
    public static string Highlight(string raw, string query, string open, string close)
    {
        if (string.IsNullOrEmpty(raw) || string.IsNullOrEmpty(query)) return raw ?? string.Empty;
        var start = StripTags(raw).IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (start < 0) return raw;
        var end = start + query.Length;
        var sb = new StringBuilder(raw.Length + open.Length + close.Length + 16);
        var plain = 0; var noParse = false;
        for (var i = 0; i < raw.Length; i++)
        {
            var tagEnd = TagAt(raw, i, noParse, out var toggles);
            if (tagEnd >= 0)
            {
                var inside = plain > start && plain < end;
                if (inside) Emit(sb, close, noParse);
                sb.Append(raw, i, tagEnd - i + 1);
                if (toggles) noParse = !noParse;
                if (inside) Emit(sb, open, noParse);
                i = tagEnd;
                continue;
            }
            if (plain == start) Emit(sb, open, noParse);
            sb.Append(raw[i]);
            plain++;
            if (plain == end) Emit(sb, close, noParse);
        }
        return sb.ToString();
    }

    // Markup inside a noparse region would show literally — step out of the region around it.
    private static void Emit(StringBuilder sb, string markup, bool inNoParse)
    {
        if (inNoParse) sb.Append(NoParseClose).Append(markup).Append(NoParseOpen);
        else sb.Append(markup);
    }
}
