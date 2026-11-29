using UnityEngine;

namespace Stellar.Infrastructure.Game;

/// <summary>An owner that rides on a field's per-frame tick (ComboBoxElement's controller): it runs right after the field's
/// own focus / Esc handling, every rendered frame the field is registered with the ticker, and is told when the field is
/// torn down — so a pop-up the owner put on a scene-root canvas never outlives its window.</summary>
internal interface ITextInputCompanion
{
    /// <summary>End of <see cref="UGuiTextInput.Tick"/>; <paramref name="focused"/> = raw field focus after this frame's Esc.</summary>
    void AfterTick(bool focused);

    /// <summary>The field is being destroyed with its window.</summary>
    void FieldDestroyed();
}

// ComboBoxElement support: the companion hook plus the few field operations its controller needs that InputElement never
// exposed (cancel a pending focus request, defocus now, read/restore the caret, reserve room on the right for the ▾).
// Split from UGuiTextInput.cs (file-size gate). Pure UnityEngine.UI like the rest of the field.
internal sealed partial class UGuiTextInput
{
    /// <summary>Optional per-frame owner (see <see cref="ITextInputCompanion"/>). Null = the field behaves exactly as before.</summary>
    internal ITextInputCompanion? Companion { get; set; }

    /// <summary>The field's box (its themed bg) — the rect a press counts as "on the field"; null when not built.</summary>
    internal RectTransform? BoxRect => _bg != null ? _bg.rectTransform : null;

    /// <summary>Raw focus — WITHOUT the single-line submit grace <see cref="IsFocused"/> adds (that grace is for the keyboard
    /// gate; a text write right after an Enter-submit must not count as typing).</summary>
    internal bool IsEditing => FieldFocused;

    /// <summary>Drop a pending <see cref="RequestFocus"/> (the combo closed before it landed).</summary>
    internal void CancelFocusRequest() { ResetFocusRequest(); _pendingCaret = -1; }

    /// <summary>End editing now if focused (the same path as Esc).</summary>
    internal void DefocusNow() { if (FieldFocused) Defocus(); }

    /// <summary>Current string selection (anchor, focus); (-1, -1) when not built.</summary>
    internal (int Anchor, int Focus) Selection
    {
        get
        {
            if (_field != null) return (_field.selectionAnchorPosition, _field.selectionFocusPosition);
            return _rich is IRichInputCaret c ? c.StringSelection : (-1, -1);
        }
    }

    /// <summary>Put the caret back at a remembered string index (selection collapsed). Used to undo the caret jump a
    /// single-line field makes on ↑/↓ (to the start / end) while those keys move the combo's highlight instead.</summary>
    internal void RestoreCaret(int index)
    {
        if (index < 0) return;
        var len = Text.Length;
        if (index > len) index = len;
        if (_field != null) { _field.selectionAnchorPosition = index; _field.selectionFocusPosition = index; }
        else if (_rich is IRichInputCaret c) c.SetStringCaret(index);
    }

    /// <summary>Keep <paramref name="px"/> clear at the right edge of the text (a ▾ drawn inside the box). Call after
    /// <see cref="ApplyStyle"/>, with the same <paramref name="leftPad"/>.</summary>
    internal void ReserveRight(float px, float leftPad)
    {
        if (_field?.textComponent != null)
        {
            var rt = _field.textComponent.rectTransform;
            rt.offsetMax = new Vector2(-(leftPad + px), rt.offsetMax.y);
            if (_placeholder != null) _placeholder.rectTransform.offsetMax = new Vector2(-(leftPad + px), 0f);
            return;
        }
        // TMP: the padded "Text Area" viewport (TmpRichInputField) holds the text, placeholder and caret.
        // GetComponent, not an `is RectTransform` cast: interop wrappers of a Transform never test as RectTransform.
        var vp = _bg != null ? _bg.transform.Find("Text Area") : null;
        var vrt = vp != null ? vp.GetComponent<RectTransform>() : null;
        if (vrt != null) vrt.offsetMax = new Vector2(-(leftPad + px), vrt.offsetMax.y);
    }
}
