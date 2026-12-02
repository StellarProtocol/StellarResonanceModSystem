using System;
using System.Collections.Generic;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using UnityEngine;
using UnityEngine.UI;

namespace Stellar.Infrastructure.Game;

// ComboBoxElement open/close state machine (see WindowBuilder.ComboBox.cs for the overview). Driven from the field's own
// per-frame tick (ITextInputCompanion.AfterTick) — so a closed, unfocused combo costs a few bool checks per frame and
// nothing else — plus three event paths: the field's onChange (a keystroke → filter), its single-line onSubmit (Enter),
// and the ticker's click-away hook (RegisterDismissable on the list panel).
//
// Why focus loss is CLASSIFIED (ComboBoxRules.ClassifyFocusLoss) instead of "lost focus = close": a press on a list row
// deselects the field on pointer-DOWN, but the row's Button picks on pointer-UP — closing on the focus edge would eat
// every click. So a press held over the list or the field waits for the release (a row click picks; otherwise the field
// takes focus back), Esc cancels, an Enter that found nothing (Pick) brings focus back, and anything else is a click
// elsewhere: Pick cancels, TypeOrPick commits the typed text (an InputElement-style blur). A list whose field never gets
// focus (back) within FocusWaitFrames closes as a cancel, so it can't be left open with nowhere to type.
internal sealed partial class WindowBuilder
{
    private sealed partial class ComboBox : ITextInputCompanion
    {
        private const int FocusWaitFrames = 45;   // field focus is deferred to its LateUpdate (+ one retry) — ~0.75 s cap
        private const string ReseedSentinel = "\u0000combo-reseed";   // FieldBinding.Last value that forces a re-sync

        private readonly WindowBuilder _b;
        private readonly WindowToken _token;
        internal readonly ComboBoxElement Element;
        internal UGuiTextInput Field = null!;
        internal GameObject FieldGo = null!;
        internal GameObject? Pill;           // Pick only
        internal Image? Ring;
        internal FieldBinding? Binding;      // TypeOrPick only

        private bool _open;
        private bool _wasFocused;
        private bool _ringFocused;
        private bool _awaitRelease;          // focus lost to a press on the list / field: wait for the release
        private bool _enterRefocus;          // Pick Enter with no match: focus is coming back
        private bool _dirty;                 // TypeOrPick: edited since it took focus / since the last commit
        private bool _queryActive;           // the field text filters (false right after ▾ / ↓: show every suggestion)
        private bool _quiet;                 // our own SetText: not a user edit
        private bool _hidePending;           // Pick: swap back to the pill on the next tick (not inside a TMP callback)
        private int _focusDeadline;
        private int _refocusFrame = -1;

        public ComboBox(WindowBuilder b, ComboBoxElement el, WindowToken token) { _b = b; Element = el; _token = token; }

        internal bool IsOpen => _open;
        private ComboBoxMode Mode => Element.Mode;
        private bool Enabled => Element.Enabled?.Invoke() ?? true;

        // ── opening ──────────────────────────────────────────────────────────────────────────────────────────────────
        // Pick: the pill was clicked. The field takes the pill's place and width, empty, with the hint. The list anchors to
        // the PILL's own rendered rect (the whole stretched capsule in a weighted cell), not the clicked rect: the caption
        // Selectable inside it can be narrower than the pill.
        internal void OpenFromPill(WindowRect clicked)
        {
            if (Pill == null || _open) return;
            var pillRt = Pill.GetComponent<RectTransform>();
            var rect = pillRt != null ? ScreenRectOf(pillRt) : clicked;
            if (Element.Width <= 0f && pillRt != null && FieldGo.GetComponent<LayoutElement>() is { } le)
                le.preferredWidth = Mathf.Max(80f, pillRt.rect.width);   // hug mode; a stretching host widens it anyway
            _hidePending = false;
            Pill.SetActive(false);
            FieldGo.SetActive(true);
            SetTextQuiet("");
            Field.SetPlaceholder(Element.Placeholder?.Invoke() ?? "");
            _queryActive = true;
            if (!Open(rect)) { ShowPill(); return; }
            Field.RequestFocus();
        }

        // TypeOrPick ▾: open every suggestion (or fold the list away again, keeping the edit and the focus).
        internal void OnToggleClick()
        {
            if (_open) { Close(); Field.RequestFocus(); return; }
            if (!Enabled) return;
            _queryActive = false;
            if (OpenAtField()) Field.RequestFocus();
        }

        private bool OpenAtField() => Open(ScreenRectOf(FieldGo.GetComponent<RectTransform>()));

        private bool Open(WindowRect anchor)
        {
            if (!BuildPopup(anchor)) return false;   // .ComboBox.Popup.cs — false: nothing to show / no canvas
            _open = true;
            _b._openCombo = this;
            _awaitRelease = _enterRefocus = false;
            _refocusFrame = -1;
            _focusDeadline = Time.frameCount + FocusWaitFrames;
            ApplyFilter(resetHighlight: true);   // .ComboBox.Keys.cs
            return true;
        }

        // ── field events ─────────────────────────────────────────────────────────────────────────────────────────────
        internal void OnTextChanged(string text)
        {
            // Esc makes the field restore its pre-edit text through onValueChanged — that is not a user edit.
            if (_quiet || Input.GetKey(KeyCode.Escape)) return;
            if (!_open)
            {
                // Raw focus: the re-sync to Value() after an Enter commit lands while the submit grace still reports focus.
                if (Mode != ComboBoxMode.TypeOrPick || !Field.IsEditing) return;
                _dirty = true;
                if (!Enabled) return;
                _queryActive = true;
                OpenAtField();
                return;
            }
            _dirty = true;
            _queryActive = true;
            ApplyFilter(resetHighlight: true);
        }

        // Enter (single-line onSubmit). uGUI ends the edit right after this returns; the field's submit grace keeps the
        // keyboard gate closed while Enter is held, so the press never reaches the game either way.
        internal void OnSubmit(string text)
        {
            if (!_open) { if (Mode == ComboBoxMode.TypeOrPick) Commit(text); return; }
            var hl = HighlightedRow();
            switch (ComboBoxRules.ResolveEnter(Mode, Highlight, FilteredCount))
            {
                case ComboEnter.PickRow: Close(); Pick(hl); break;
                case ComboEnter.CommitRow: var v = RowValue(hl); Close(); SetTextQuiet(v); Commit(v); break;
                case ComboEnter.CommitText: Close(); Commit(text); break;
                default: _enterRefocus = true; Field.RequestFocus(); break;   // Pick, no match: stay open
            }
        }

        // A row was clicked (its Button, on release).
        internal void OnRowClicked(int row)
        {
            if (!_open) return;
            if (Mode == ComboBoxMode.Pick) { Close(); Pick(row); return; }
            var v = RowValue(row);
            Close();
            SetTextQuiet(v);
            Commit(v);
        }

        // Ticker click-away hook (the list panel is the dismissable root): Esc, or a press outside the panel.
        private void OnTickerDismiss()
        {
            if (!_open) return;
            if (Input.GetKeyDown(KeyCode.Escape)) { Cancel(); return; }
            if (PointerOverField()) return;   // placing the caret / the ▾ button keeps the list
            ClickAway();
        }

        // ── per frame ────────────────────────────────────────────────────────────────────────────────────────────────
        public void AfterTick(bool focused)
        {
            if (_hidePending) ShowPill();
            // Someone else closed our pop-up (another dropdown/combo opened, CloseOpenPopups on edit-exit): reset quietly.
            if (_open && _b._openDropdownLayer != Layer) ResetClosed();
            if (_open && _pics.Count > 0) TickPictures();   // .ComboBox.RowExtras.cs — ≤ 10 Hz, only rows with a Picture
            if (focused != _ringFocused) SetRingFocused(focused);
            if (_open) TickOpen(focused);
            else TickClosed(focused);
            _wasFocused = focused;
        }

        private void TickOpen(bool focused)
        {
            var frame = Time.frameCount;
            if (Input.GetKeyDown(KeyCode.Escape)) { Cancel(); return; }
            if (focused)
            {
                if (!_wasFocused) { _enterRefocus = false; _awaitRelease = false; _refocusFrame = -1; }
                TickKeys();   // .ComboBox.Keys.cs — ↑/↓ highlight + caret guard
                return;
            }
            if (_wasFocused)
            {
                var held = (Input.GetMouseButton(0) || Input.GetMouseButton(1)) && (PointerOverPanel() || PointerOverField());
                var loss = ComboBoxRules.ClassifyFocusLoss(false, held, _enterRefocus);
                if (loss == ComboFocusLoss.ClickAway) { ClickAway(); return; }
                if (loss == ComboFocusLoss.AwaitRelease) _awaitRelease = true;
                _focusDeadline = frame + FocusWaitFrames;
            }
            if (_awaitRelease)
            {
                // Refocus one frame AFTER the release: the row Button's click (pointer-up) runs in the EventSystem's
                // Update, which may come after this tick — it must close the list before focus is asked back.
                if (!Input.GetMouseButton(0) && !Input.GetMouseButton(1)) { _awaitRelease = false; _refocusFrame = frame + 1; }
                _focusDeadline = frame + FocusWaitFrames;
                return;
            }
            if (_refocusFrame >= 0 && frame >= _refocusFrame)
            {
                _refocusFrame = -1; Field.RequestFocus(); _focusDeadline = frame + FocusWaitFrames;
                return;
            }
            if (frame > _focusDeadline) Cancel();
        }

        // Closed. Pick: nothing (the field is hidden). TypeOrPick: an InputElement with extras — ↓/↑ opens the list, a blur
        // commits an edit, Esc restores the value.
        private void TickClosed(bool focused)
        {
            if (Mode != ComboBoxMode.TypeOrPick) return;
            if (focused)
            {
                if (!_wasFocused) _dirty = false;
                if (TickClosedKeys() && Enabled) { _queryActive = false; OpenAtField(); }   // .ComboBox.Keys.cs
                return;
            }
            if (!_wasFocused) return;
            if (Input.GetKey(KeyCode.Escape)) Restore();
            else if (_dirty) Commit(Field.Text);
        }

        public void FieldDestroyed()
        {
            if (!_open) return;
            if (_b._openDropdownLayer == Layer && Layer != null) _b.CloseDropdown();
            ResetClosed();
        }

        // ── closing ──────────────────────────────────────────────────────────────────────────────────────────────────
        private void ClickAway()
        {
            if (!ComboBoxRules.ClickAwayCommits(Mode)) { Cancel(); return; }
            var text = Field.Text;
            var commit = _dirty;
            Close();
            if (commit) Commit(text);
        }

        private void Cancel()
        {
            Close();
            if (Mode == ComboBoxMode.TypeOrPick) Restore();
        }

        // Close the list (destroying OUR pop-up only) and drop every pending focus/refocus.
        private void Close()
        {
            if (!_open) return;
            if (_b._openDropdownLayer == Layer && Layer != null) _b.CloseDropdown();
            ResetClosed();
        }

        private void ResetClosed()
        {
            _open = false;
            if (_b._openCombo == this) _b._openCombo = null;
            ForgetPopup();   // .ComboBox.Popup.cs
            _awaitRelease = _enterRefocus = false;
            _refocusFrame = -1;
            if (Mode != ComboBoxMode.Pick) return;
            Field.CancelFocusRequest();
            // Defocus + the swap back to the pill run on the next tick: this can be inside the field's own onSubmit
            // (TMP deactivates and clears the selection itself right after it), so never tear it down from in there.
            _hidePending = true;
        }

        private void ShowPill()
        {
            _hidePending = false;
            if (_open || Pill == null) return;
            Field.DefocusNow();
            if (FieldGo != null && FieldGo.activeSelf) FieldGo.SetActive(false);
            if (!Pill.activeSelf) Pill.SetActive(true);
        }

        // ── results ──────────────────────────────────────────────────────────────────────────────────────────────────
        private void Pick(int row)
        {
            if (row < 0) return;
            try { Element.OnPick?.Invoke(row); }
            catch (Exception ex) { DropdownPickThrewDiag(ex); }   // never let a plugin callback break the overlay
        }

        private void Commit(string text)
        {
            _dirty = false;
            try { Element.OnCommit?.Invoke(text ?? ""); }
            catch (Exception ex) { DropdownPickThrewDiag(ex); }
            if (Binding != null) Binding.Last = ReseedSentinel;   // next refresh re-syncs to Value(): a rejected value reverts
        }

        private void Restore()
        {
            _dirty = false;
            SetTextQuiet(Element.Value?.Invoke() ?? "");
        }

        private void SetTextQuiet(string text)
        {
            _quiet = true;
            try { Field.SetText(text); }
            finally { _quiet = false; }
        }

        // ── ring + pointer ───────────────────────────────────────────────────────────────────────────────────────────
        // Pick's field only shows while its list is open, so its ring is accent from the first frame (focus lands ~2
        // frames later); TypeOrPick's follows the focus.
        private void SetRingFocused(bool focused)
        {
            _ringFocused = focused;
            if (Ring != null) Ring.color = _b.ComboRingColor(focused || Mode == ComboBoxMode.Pick);
        }

        internal void ReapplyRing() => SetRingFocused(_ringFocused);

        private bool PointerOverField()
        {
            var rt = Field.BoxRect;
            return rt != null && rt.gameObject.activeInHierarchy
                && RectTransformUtility.RectangleContainsScreenPoint(rt, Input.mousePosition, null);
        }
    }
}
