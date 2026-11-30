using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Il2CppInterop.Runtime;
using UnityEngine;
namespace Stellar.Infrastructure.Game;

// GameUiClock — diagnostics (env STELLAR_FREEZE_UI_DIAG=1, off by default): at most one line a second while frozen, so a
// failed in-game run tells which case it is — no game play seen (hits all 0), tweens not playing, targets the filter
// rejects, a Manual/Normal split the step does not cover, or DOTween.timeScale itself at 0 (it multiplies BOTH deltas).
internal sealed partial class GameUiClock
{
    internal const string DiagEnvVar = "STELLAR_FREEZE_UI_DIAG";
    private static readonly string[] UpdateNames = { "normal", "late", "fixed", "manual" };
    private readonly bool _diag = Environment.GetEnvironmentVariable(DiagEnvVar) == "1";
    private readonly int[] _hitBase = new int[UiClockPatch.Hits.Length];
    private readonly int[] _byUpdate = new int[4];
    private readonly Dictionary<IntPtr, int> _byClass = new();
    private readonly Dictionary<IntPtr, string> _className = new();
    private float _nextDiag;

    private void DiagBegin()
    {
        if (!_diag) return;
        Array.Copy(UiClockPatch.Hits, _hitBase, _hitBase.Length);
        _nextDiag = 0f;
    }

    private void DiagTick()
    {
        var now = Time.realtimeSinceStartup;
        if (now < _nextDiag) return;
        _nextDiag = now + 1f;
        var scan = _scan!;
        int active = 0, playing = 0, independent = 0, noTarget = 0;
        Array.Clear(_byUpdate);
        _byClass.Clear();
        var n = scan.Open(out var arr);
        for (var i = 0; i < n; i++)
        {
            var p = UiTweenScan.At(arr, i);
            if (p == 0) continue;
            active++;
            if (!scan.Playing(p)) continue;
            playing++;
            if (scan.Independent(p)) independent++;
            var u = scan.UpdateType(p);
            if (u >= 0 && u < 4) _byUpdate[u]++;
            var target = scan.Target(p);
            if (target == 0) { noTarget++; continue; }
            var k = IL2CPP.il2cpp_object_get_class(target);
            _byClass[k] = _byClass.TryGetValue(k, out var c) ? c + 1 : 1;
        }
        _log.Info(DiagLine(active, playing, independent, noTarget, scan.GlobalTimeScale()));
    }

    private string DiagLine(int active, int playing, int independent, int noTarget, float dotweenScale)
    {
        var sb = new StringBuilder(384);
        sb.Append(Tag).Append("ui-clock diag: tweens active=").Append(active).Append(" playing=").Append(playing)
          .Append(" independent=").Append(independent).Append(" | update ");
        for (var i = 0; i < 4; i++) sb.Append(i == 0 ? "" : " ").Append(UpdateNames[i]).Append('=').Append(_byUpdate[i]);
        sb.Append(" | targets null=").Append(noTarget);
        var classes = new List<KeyValuePair<IntPtr, int>>(_byClass);
        classes.Sort((a, b) => b.Value.CompareTo(a.Value));
        for (var i = 0; i < classes.Count && i < 8; i++) sb.Append(' ').Append(ClassName(classes[i].Key)).Append('=').Append(classes[i].Value);
        if (classes.Count > 8) sb.Append(" +").Append(classes.Count - 8).Append(" types");
        sb.Append(" | DOTween.timeScale=").Append(dotweenScale.ToString("0.###")).Append(" Time.timeScale=").Append(Time.timeScale.ToString("0.###"));
        sb.Append(" | hits");
        var names = ContainerMethods.Length;
        for (var i = 0; i < UiClockPatch.Hits.Length; i++)
        {
            var name = i < names ? ContainerMethods[i] : "ZUIAnim." + UiAnimMethods[i - names];
            sb.Append(' ').Append(name).Append('=').Append(UiClockPatch.Hits[i] - _hitBase[i]);
        }
        sb.Append(" | switched by play=").Append(_byCall).Append(" by target=").Append(_byPoll).Append(" manual=").Append(_manual)
          .Append(" animators=").Append(_ledger.AnimatorsSwitched).Append(" plays=").Append(_calls).Append(" polls=").Append(_ledger.Sweeps);
        return sb.ToString();
    }

    private string ClassName(IntPtr klass)
    {
        if (_className.TryGetValue(klass, out var name)) return name;
        name = Marshal.PtrToStringAnsi(IL2CPP.il2cpp_class_get_name(klass)) ?? "?";
        _className[klass] = name;
        return name;
    }
}
