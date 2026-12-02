using UnityEngine;
using UnityEngine.UI;

namespace Stellar.Infrastructure.Game;

// One text of the combo list (row label, right text, empty / hint line). The TMP styled face like the Pill dropdown's rows
// (both weights from one face, Thai mark positioning), with rich text ON (RichEmoji: TMP tag parsing — the plugin's muted
// spans and the accent match markup — and an ellipsis cut that never leaves a tag open; a plain Ellipsize would cut
// mid-tag). Falls back to a legacy rich Text + Thai twin only when TMP is unavailable.
internal sealed partial class WindowBuilder
{
    // STELLAR0003: Create would otherwise take 6 parameters.
    private readonly record struct ComboLabelSpec(string Text, int Size, Color Color)
    {
        public bool Bold { get; init; }
        public bool Italic { get; init; }
        public bool Ellipsis { get; init; } = true;
    }

    private sealed class ComboLabel
    {
        private IStyledTextHandle? _tmp;
        private Text? _legacy;
        private ThaiTmpTwin? _twin;
        private string _shown = "";
        private GameObject _go = null!;

        public static ComboLabel Create(WindowBuilder b, Transform parent, ComboLabelSpec spec)
        {
            var l = new ComboLabel { _shown = spec.Text ?? "" };
            l._tmp = StyledTextFactory.CreateBold?.Invoke(parent, new StyledTextSpec(l._shown, spec.Size, spec.Color, wrap: false)
            {
                Bold = spec.Bold, Italic = spec.Italic, Ellipsis = spec.Ellipsis, RichEmoji = true,
            });
            if (l._tmp?.Go != null) { l._go = l._tmp.Go; return l; }
            l._tmp = null;
            var go = UGuiPrimitives.NewChild("Label", parent);
            var t = LegacyText.Add(go);
            UGuiPrimitives.ConfigureText(t, spec.Size, TextAnchor.MiddleLeft, bold: false);
            t.alignByGeometry = true; b.ApplyMenuFont(t); t.color = spec.Color;
            t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Truncate;
            t.fontStyle = spec.Italic ? FontStyle.Italic : UGuiPrimitives.EmphasisStyle(spec.Bold, l._shown);
            LegacyText.Set(t, l._shown, ref l._twin);
            l._legacy = t; l._go = go;
            return l;
        }

        /// <summary>Takes the row's spare width and may shrink to nothing (the ellipsis cut fits it).</summary>
        public void Flexible()
        {
            var le = _go.GetComponent<LayoutElement>() ?? _go.AddComponent<LayoutElement>();
            le.minWidth = 0f; le.flexibleWidth = 1f;
        }

        /// <summary>Never shrinks: min width = its natural width (right-aligned muted text).</summary>
        public void Rigid()
        {
            var le = _go.GetComponent<LayoutElement>() ?? _go.AddComponent<LayoutElement>();
            var rt = _go.GetComponent<RectTransform>();
            le.minWidth = rt != null ? Mathf.Ceil(LayoutUtility.GetPreferredWidth(rt)) + 1f : 0f;
            le.flexibleWidth = 0f;
        }

        public void Set(string s)
        {
            s ??= "";
            if (s == _shown) return;
            _shown = s;
            if (_tmp != null) _tmp.SetText(s);
            else if (_legacy != null) LegacyText.Set(_legacy, s, ref _twin);
        }

        /// <summary>Re-tint (the row action glyph's hover colour).</summary>
        public void SetColor(Color c)
        {
            if (_tmp != null) _tmp.SetColor(c);
            else if (_legacy != null) _legacy.color = c;
        }

        /// <summary>Re-cut the ellipsis to the current width (after a layout pass). No-op for the legacy fallback.</summary>
        public void Fit() => _tmp?.FitToRect();
    }
}
