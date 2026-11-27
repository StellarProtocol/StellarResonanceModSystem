using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Stellar.Infrastructure.Game;

// ComboBoxElement keys + filtering. ↑/↓ are read here, per frame, only while the combo's field has focus (a closed,
// unfocused combo never gets this far). Enter and Esc are not: Enter arrives as the field's single-line onSubmit
// (.ComboBox.Session.cs OnSubmit) and Esc is read once per frame by the session while the list is open.
//
// Keeping the keys from the game: while the field is focused the framework's KeyboardInputGate already suppresses the
// game's keyboard (Rewired), exactly as for an InputElement, so ↑/↓/Enter/Esc never move the character or open a game
// menu; the submit grace covers the Enter that ends the edit. Keeping them from the FIELD: a single-line uGUI/TMP field
// jumps its caret to the start on ↑ and to the end on ↓. The guard below remembers the caret while no arrow is held and
// puts it back on every frame an arrow is held (and the frame after), so the jump never sticks — whichever of the
// EventSystem (which feeds the field its keys) and this ticker runs first in the frame.
internal sealed partial class WindowBuilder
{
    private sealed partial class ComboBox
    {
        private const float RepeatDelay = 0.40f;   // hold ↑/↓: first repeat after this …
        private const float RepeatEvery = 0.05f;   // … then every this (≈ the OS key repeat)

        private readonly List<int> _filtered = new();
        private int _highlight = -1;               // index into _filtered (-1 = none)
        private int _repeatDir;
        private float _repeatAt;
        private int _arrowFrame = -10;
        private int _savedCaret = -1;

        private int Highlight => _highlight;
        private int FilteredCount => _filtered.Count;
        private int HighlightedRow() => _highlight >= 0 && _highlight < _filtered.Count ? _filtered[_highlight] : -1;
        private string RowValue(int row) => row >= 0 && row < _rows.Count ? _rows[row].Value : "";

        // Open + focused.
        private void TickKeys()
        {
            var step = ArrowStep();
            GuardCaret();
            if (step == 0) return;
            var next = ComboBoxRules.MoveHighlight(Mode, _highlight, step, _filtered.Count);
            if (next == _highlight) return;
            _highlight = next;
            PaintVisible();
            ScrollIntoView();
            UpdateHint();
        }

        // TypeOrPick closed + focused: true = ↑/↓ pressed (open the full list).
        private bool TickClosedKeys()
        {
            var step = ArrowStep();
            GuardCaret();
            return step != 0;
        }

        // -1 / +1 on a press or a held repeat, else 0.
        private int ArrowStep()
        {
            var now = Time.unscaledTime;
            if (Input.GetKeyDown(KeyCode.DownArrow)) { _repeatDir = 1; _repeatAt = now + RepeatDelay; return 1; }
            if (Input.GetKeyDown(KeyCode.UpArrow)) { _repeatDir = -1; _repeatAt = now + RepeatDelay; return -1; }
            if (_repeatDir == 0) return 0;
            if (!Input.GetKey(_repeatDir > 0 ? KeyCode.DownArrow : KeyCode.UpArrow)) { _repeatDir = 0; return 0; }
            if (now < _repeatAt) return 0;
            _repeatAt = now + RepeatEvery;
            return _repeatDir;
        }

        private void GuardCaret()
        {
            var frame = Time.frameCount;
            if (Input.GetKey(KeyCode.UpArrow) || Input.GetKey(KeyCode.DownArrow)
                || Input.GetKeyUp(KeyCode.UpArrow) || Input.GetKeyUp(KeyCode.DownArrow)) _arrowFrame = frame;
            if (frame <= _arrowFrame + 1) { Field.RestoreCaret(_savedCaret); return; }
            _savedCaret = Field.Selection.Focus;
        }

        // A keystroke (or the open): filter the snapshot, reset the highlight, re-show the rows. Never per frame.
        private void ApplyFilter(bool resetHighlight)
        {
            var query = _queryActive ? Field.Text ?? "" : "";
            ComboBoxRules.Filter(_keys, query, _filtered);
            _highlight = resetHighlight ? ComboBoxRules.InitialHighlight(Mode, _filtered.Count)
                : ComboBoxRules.MoveHighlight(Mode, _highlight, 0, _filtered.Count);
            for (var i = 0; i < _rows.Count; i++) _rows[i].Visible = false;
            for (var i = 0; i < _filtered.Count; i++)
            {
                var v = _rows[_filtered[i]];
                v.Visible = true;
                v.Label.Set(ComboBoxRules.Highlight(v.Raw, query, _markOpen, _markClose));
            }
            for (var i = 0; i < _rows.Count; i++)
                if (_rows[i].Go.activeSelf != _rows[i].Visible) _rows[i].Go.SetActive(_rows[i].Visible);
            if (_empty != null) _empty.SetActive(_filtered.Count == 0);
            ApplyRowsLayout();
            PaintVisible();
            UpdateHint();
            Relayout();
        }

        // The capped viewport follows the visible count (min(count, cap) rows), scrolled back to the top.
        private void ApplyRowsLayout()
        {
            if (_scrollLe == null) return;
            var n = Mathf.Min(_filtered.Count, _cap);
            _scrollLe.minHeight = _scrollLe.preferredHeight = n > 0 ? n * PillDdItemHeight + (n - 1) * PillDdItemGap : 0f;
            var host = _scrollLe.gameObject;
            if (host.activeSelf != n > 0) host.SetActive(n > 0);
            _scroll?.StopMovement();
            if (_content != null) _content.anchoredPosition = new Vector2(_content.anchoredPosition.x, 0f);
        }

        private void PaintVisible()
        {
            for (var i = 0; i < _filtered.Count; i++)
            {
                var v = _rows[_filtered[i]];
                v.Highlighted = i == _highlight;
                Paint(v);
            }
        }

        private static void Paint(RowView v)
        {
            if (v.Bg == null) return;
            v.Bg.color = v.Hovered || v.Highlighted ? v.Hover : v.Rest;
            if (v.Ring != null && v.Ring.enabled != v.Highlighted) v.Ring.enabled = v.Highlighted;
        }

        private void ScrollIntoView()
        {
            if (_content == null || _scrollLe == null || _highlight < 0) return;
            var cur = _content.anchoredPosition.y;
            var next = ComboBoxRules.ScrollToKeep(_highlight, PillDdItemHeight, PillDdItemGap, _scrollLe.preferredHeight, cur);
            if (Mathf.Abs(next - cur) < 0.01f) return;
            _scroll?.StopMovement();
            _content.anchoredPosition = new Vector2(_content.anchoredPosition.x, next);
        }

        // The hint line shows the "typed" or the "highlighted" text; hidden when that one is empty.
        private void UpdateHint()
        {
            if (_hint == null || _hintLabel == null) return;
            var text = _highlight >= 0 ? _hintHighlighted : _hintTyped;
            var show = !string.IsNullOrEmpty(text);
            if (show) _hintLabel.Set(text!);
            if (_hint.activeSelf != show) { _hint.SetActive(show); Relayout(); }
        }

        // Size the card to what is shown (hidden entirely when nothing is), place it, then cut the labels to their width.
        private void Relayout()
        {
            if (_panel == null) return;
            var any = _filtered.Count > 0 || _empty != null || (_hint != null && _hint.activeSelf);
            if (_panel.gameObject.activeSelf != any) _panel.gameObject.SetActive(any);
            if (!any) return;
            LayoutRebuilder.ForceRebuildLayoutImmediate(_panel);
            PositionPanel();
            for (var i = 0; i < _filtered.Count; i++) _rows[_filtered[i]].Label.Fit();
            _hintLabel?.Fit();
        }
    }
}
