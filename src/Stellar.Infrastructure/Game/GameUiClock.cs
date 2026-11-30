using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Stellar.Abstractions.Services;
using Stellar.Infrastructure.Hooks;
using UnityEngine;
namespace Stellar.Infrastructure.Game;

/// <summary>Keeps the GAME's own UI animating on real time while the scene freeze holds <c>Time.timeScale = 0</c>
/// (<see cref="GameClockPause"/>): without it every game window's Open/Close tween stalls halfway — Camera Mode's side drawers
/// stay "partially frozen" and answer only after unfreeze (KB <c>Freeze-TimeScale-UI-Animations.md</c>). The world stays
/// frozen: only UI tweens and <c>ZUIAnim</c>-owned Animators are switched, and only while the pause holds. The book is
/// <see cref="UiClockLedger{T}"/>, the table reader <see cref="UiTweenScan"/>, the patches <see cref="UiClockPatch"/>,
/// install in <c>GameUiClock.Bind.cs</c>, diagnostics in <c>GameUiClock.Diag.cs</c>.
/// <para><b>Tweens.</b> The game drives its DOTween tweens from <c>Panda.ZUi.ZDOTweenMgr.LateUpdate(deltaTime)</c>, whose
/// body is <c>TweenManager.Update(UpdateType.Manual, dt × DOTween.timeScale, dt × DOTween.timeScale)</c> — the SAME scaled
/// delta for both (release_4.7 machine code) — so a Manual tween's <c>isIndependentUpdate</c> alone changes nothing while
/// paused: each paused frame with a switched Manual tween also runs <c>DOTween.ManualUpdate(0, Time.unscaledDeltaTime)</c>
/// (an independent Manual tween advances by real time, every other one by 0 — what the game's own call gives it while
/// paused). A Normal/Late tween needs only the flag. Which tweens are UI, two ways:
/// <list type="number">
/// <item><b>By the play</b>: what a <c>ZDoTweenProviderContainer</c> play changes in the tween table between its prefix and
/// postfix (<see cref="UiTweenScan.Diff"/>). This is how the game's own windows are found: their provider tweens have NO
/// target (round-1 build: <c>switched=0</c> with drawers stuck — the target filter rejected them).</item>
/// <item><b>By the target</b> (the poll — first paused frame, every <see cref="UiClockLedger{T}.PollEvery"/> paused frames,
/// and the frame after a play): a playing tween whose target is UI (a RectTransform, or a Component / GameObject on one) —
/// UI tweens started by any other path, and ones already playing at the press. Bounded: ≤<see cref="PollCap"/> slots per
/// poll (a rolling cursor), raw reads, no allocation (target class verdicts cached per freeze).</item>
/// </list></para>
/// <para><b>Animators.</b> A <c>ZUIAnim</c> about to play has ITS OWN Animator switched to <c>AnimatorUpdateMode.UnscaledTime</c>.
/// No other Animator is ever touched (characters run Animancer on Animators: switching those would unfreeze them). One
/// already playing at the press is not swept (the game keeps no registry; finding them is a scene-wide object search).</para>
/// <para><b>Restore on unfreeze</b> (both kinds): the game DOES write the clock itself (hit-stop / slow motion — see
/// <see cref="TimeScalePatch"/>), so a UI tween or Animator left on real time would no longer follow those; each switched one
/// gets its own value back (<see cref="UiClockLedger{T}.RestoresAnimator"/> / <see cref="UiClockLedger{T}.RestoresTween"/>).
/// A switched tween is GC-pinned until then, so the restore's raw write never lands on a collected object.</para>
/// <para>Installed on the first freeze for the session; outside a freeze the patches return at once and the paused-frame
/// step does not run. Kill switch <see cref="EnvVar"/>=0; diagnostics <see cref="DiagEnvVar"/>=1. Main thread.</para></summary>
internal sealed partial class GameUiClock
{
    internal const string EnvVar = "STELLAR_FREEZE_UI_CLOCK";
    internal const string ContainerType = "Panda.ZUi.ZDoTweenProviderContainer";
    internal const string UiAnimType = "Panda.ZUi.ZUIAnim";
    internal static readonly string[] ContainerMethods = { "Restart", "Play", "PlayForward", "PlayBackwards", "CoroPlay" };
    internal static readonly string[] UiAnimMethods = { "PlayOnce", "PlayLoop", "PlayByTime", "CoroPlayOnce" };
    /// <summary>Table slots read per poll.</summary>
    internal const int PollCap = 512;
    private const int TargetCacheCap = 4096;
    private const string Tag = "[FreeCam] ";
    private const int ManualUpdateType = 3;   // DG.Tweening.UpdateType.Manual

    private readonly Stellar.Application.Abstractions.IGameTypeRegistry _types;
    private readonly IPluginLog _log;
    private readonly UiClockLedger<object> _ledger = new();
    private readonly LazyHookInstall _hooks = new();
    private readonly List<nint> _pins = new(64);                   // GC handle per ledger tween, same order
    private readonly Dictionary<nint, bool> _uiTarget = new(256);  // target pointer → is UI (this freeze)
    private bool _bound, _frameWarned;
    private int _manual, _byCall, _byPoll, _calls, _failed, _restoredTweens, _restoredAnimators, _depth, _cursor;
    private UiTweenScan? _scan;

    public GameUiClock(Stellar.Application.Abstractions.IGameTypeRegistry types, IPluginLog log)
    {
        _types = types;
        _log = log;
    }

    /// <summary>Makes the patches installable (hot-update ready); they install on the first freeze.</summary>
    public void Arm(HarmonyGameMethodHooker hooker) => _hooks.Arm(() => Install(hooker));

    /// <summary>The clock pause started (true) or ended (false).</summary>
    public void SetPaused(bool paused)
    {
        if (paused)
        {
            _hooks.Request();
            if (!_bound || _ledger.Active) return;
            _manual = _byCall = _byPoll = _calls = _failed = _restoredTweens = _restoredAnimators = _depth = _cursor = 0;
            _uiTarget.Clear();
            _ledger.Begin();
            DiagBegin();
            return;
        }
        if (!_ledger.Active) return;
        _ledger.End();
        Restore();
        _log.Info($"{Tag}game UI clock: tweens switched={_ledger.TweensSwitched} (by play={_byCall} by target={_byPoll} " +
                  $"manual={_manual}) restored={_restoredTweens}, animators switched={_ledger.AnimatorsSwitched} " +
                  $"restored={_restoredAnimators}, plays={_calls} polls={_ledger.Sweeps} overflow={_ledger.Overflow} failed={_failed}");
    }

    /// <summary>Every paused frame (the unscaled frame driver): the due poll, then the real-time step of the switched Manual
    /// tweens, then the (env-gated) diagnostics. Nothing while not paused.</summary>
    public void PausedFrame()
    {
        if (!_ledger.Active) return;
        _depth = 0;   // a container play never spans frames: one whose postfix was skipped (it threw) must not wedge the next
        try
        {
            if (_ledger.TakeSweep()) Poll();
            if (_manual > 0) _manualUpdate!(0f, Time.unscaledDeltaTime);
            if (_diag) DiagTick();
        }
        catch (Exception ex)
        {
            if (_frameWarned) return;
            _frameWarned = true;
            _log.Warning(Tag + "game UI clock: the paused-frame step threw: " + ex.Message);
        }
    }

    // A container play starts (prefix): snapshot the table at the outermost call (a play can nest: CoroPlay → Restart).
    internal void OnContainerEnter()
    {
        if (!_ledger.Active) return;
        if (_depth++ == 0) _scan!.Snapshot();
    }

    // … and ends (postfix): switch what it changed, and poll next frame (a tween the play starts lazily).
    internal void OnContainerExit()
    {
        if (!_ledger.Active || _depth == 0 || --_depth > 0) return;
        _calls++;
        var n = _scan!.Diff();
        var changed = _scan.Changed;
        for (var i = 0; i < n; i++) Switch(changed[i], _scan.Target(changed[i]), byPlay: true);
        _ledger.RequestSweep();
    }

    internal void OnUiAnimPlaying(Il2CppObjectBase uiAnim)
    {
        if (!_ledger.Active || _animatorOf!(uiAnim) is not Il2CppObjectBase animator) return;
        if (_ledger.NoteAnimator(animator, animator.Pointer, _mode!(animator))) _setMode!(animator, UiClockLedger<object>.UnscaledMode);
    }

    private void Poll()
    {
        var scan = _scan!;
        var n = scan.Open(out var arr);
        if (_cursor >= n) _cursor = 0;
        var end = Math.Min(n, _cursor + PollCap);
        for (var i = _cursor; i < end; i++)
        {
            var p = UiTweenScan.At(arr, i);
            if (p == 0 || !scan.Playing(p) || scan.Independent(p)) continue;
            var target = scan.Target(p);
            if (IsUiTarget(target)) Switch(p, target, byPlay: false);
        }
        _cursor = end >= n ? 0 : end;
    }

    private void Switch(nint tween, nint target, bool byPlay)
    {
        var note = _ledger.NoteTween(tween, target);
        if (note == TweenNote.Refused) return;
        if (note == TweenNote.New)
        {
            _pins.Add(IL2CPP.il2cpp_gchandle_new(tween, false));   // keeps it alive for the restore's raw write
            if (_scan!.UpdateType(tween) == ManualUpdateType) _manual++;
            if (byPlay) _byCall++; else _byPoll++;
        }
        _scan!.SetIndependent(tween, true);
    }

    // UI = the target's transform is a RectTransform (a uGUI object). A world tween's target is a plain Transform, a material,
    // a light, a camera, a value holder — or none (then nothing tells it apart: only the play attribution can claim it).
    private bool IsUiTarget(nint target)
    {
        if (target == 0) return false;
        if (_uiTarget.TryGetValue(target, out var known)) return known;
        var klass = IL2CPP.il2cpp_object_get_class(target);
        bool ui;
        if (klass == _rectTransformClass) ui = true;
        else if (klass == _transformClass) ui = false;
        else
        {
            // Rare (once per distinct target per freeze): a wrapper to ask Unity for the transform.
            try
            {
                var o = new Il2CppSystem.Object(target);
                var t = o.TryCast<Transform>() ?? o.TryCast<Component>()?.transform ?? o.TryCast<GameObject>()?.transform;
                ui = t is not null && t.TryCast<RectTransform>() is not null;
            }
            catch { ui = false; }   // a destroyed Unity object
        }
        if (_uiTarget.Count < TargetCacheCap) _uiTarget[target] = ui;
        return ui;
    }

    private void Restore()
    {
        foreach (var (h, original) in _ledger.Animators)
        {
            try
            {
                if (h is UnityEngine.Object u && u == null) continue;   // destroyed with its window
                if (!UiClockLedger<object>.RestoresAnimator(_mode!(h))) continue;
                _setMode!(h, original);
                _restoredAnimators++;
            }
            catch { _failed++; }
        }
        var tweens = _ledger.Tweens;
        for (var i = 0; i < tweens.Count; i++)
        {
            var (key, recorded) = tweens[i];
            try
            {
                if (!UiClockLedger<object>.RestoresTween(_scan!.Independent(key), _scan.Target(key), recorded)) continue;
                _scan.SetIndependent(key, false);
                _restoredTweens++;
            }
            catch { _failed++; }
            finally { if (i < _pins.Count) IL2CPP.il2cpp_gchandle_free(_pins[i]); }
        }
        _pins.Clear();
    }
}
