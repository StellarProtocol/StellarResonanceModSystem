using System;
using System.Linq.Expressions;
using System.Reflection;
using Il2CppInterop.Runtime.InteropTypes;
using Stellar.Abstractions.Services;
using Stellar.Infrastructure.Hooks;
using UnityEngine;
namespace Stellar.Infrastructure.Game;

/// <summary>Keeps the GAME's own UI animating on real time while the scene freeze holds <c>Time.timeScale = 0</c>
/// (<see cref="GameClockPause"/>): without it every game window's Open/Close tween stalls halfway — Camera Mode's side drawers
/// stay "partially frozen" and answer only after unfreeze (KB <c>Freeze-TimeScale-UI-Animations.md</c>). The world stays
/// frozen: only UI-owned tweens and <c>ZUIAnim</c>-owned Animators are switched, and only while the pause holds. The book
/// is <see cref="UiClockLedger{T}"/>; the prefixes are <see cref="UiClockPatch"/>.
/// <para><b>Tweens.</b> The game drives its DOTween tweens from <c>Panda.ZUi.ZDOTweenMgr.LateUpdate(deltaTime)</c>, whose
/// body is <c>TweenManager.Update(UpdateType.Manual, dt × DOTween.timeScale, dt × DOTween.timeScale)</c> — the SAME scaled
/// delta for both, fed from <c>GameUpdater.LateUpdate</c> → <c>Time.deltaTime</c> (release_4.7 machine code) — so a Manual
/// tween's <c>isIndependentUpdate</c> alone changes nothing while paused. So: a playing tween whose target is UI (a
/// RectTransform, or a Component / GameObject on one: provider, CanvasGroup, Graphic) is flipped to independent, and each
/// paused frame runs one extra <c>DOTween.ManualUpdate(0, Time.unscaledDeltaTime)</c>: an independent Manual tween advances by
/// real time, every other one by 0 (exactly what the game's own call gives it while paused). A tween on DOTween's own
/// Normal/Late loop needs only the flag (its component already passes the unscaled delta). The sweep runs on the first paused
/// frame (tweens already playing at the press) and on the frame after a <c>ZDoTweenProviderContainer</c> play.</para>
/// <para><b>Animators.</b> A <c>ZUIAnim</c> about to play has ITS OWN Animator switched to <c>AnimatorUpdateMode.UnscaledTime</c>.
/// No other Animator is ever touched (characters run Animancer on Animators: switching those would unfreeze them). One
/// already playing at the press is not swept (finding them is a scene-wide object search).</para>
/// <para><b>Restore on unfreeze</b> (both kinds): the game DOES write the clock itself (hit-stop / slow motion — see
/// <see cref="TimeScalePatch"/>), so a UI tween or Animator left on real time would no longer follow those; each switched one
/// gets its own value back (<see cref="UiClockLedger{T}.RestoresAnimator"/> / <see cref="UiClockLedger{T}.RestoresTween"/>).</para>
/// <para>Installed on the first freeze for the session; outside a freeze the prefixes return at once and the paused-frame
/// step does not run. Kill switch <see cref="EnvVar"/>=0. Main thread.</para></summary>
internal sealed class GameUiClock
{
    internal const string EnvVar = "STELLAR_FREEZE_UI_CLOCK";
    internal const string ContainerType = "Panda.ZUi.ZDoTweenProviderContainer";
    internal const string UiAnimType = "Panda.ZUi.ZUIAnim";
    internal static readonly string[] ContainerMethods = { "Restart", "Play", "PlayForward", "PlayBackwards", "CoroPlay" };
    internal static readonly string[] UiAnimMethods = { "PlayOnce", "PlayLoop", "PlayByTime", "CoroPlayOnce" };
    private const string Tag = "[FreeCam] ";
    private const int ManualUpdateType = 3;   // DG.Tweening.UpdateType.Manual

    private readonly Stellar.Application.Abstractions.IGameTypeRegistry _types;
    private readonly IPluginLog _log;
    private readonly UiClockLedger<object> _ledger = new();
    private readonly LazyHookInstall _hooks = new();
    private bool _bound, _frameWarned;
    private int _manual, _failed, _restoredTweens, _restoredAnimators;

    // Bound once at install (compiled accessors, no per-call reflection lookup).
    private Func<object, object?>? _animatorOf, _target, _playing;
    private Func<object, int>? _mode, _updateType, _count;
    private Action<object, int>? _setMode;
    private Func<object, bool>? _independent;
    private Action<object, bool>? _setIndependent;
    private Func<object, int, object?>? _item;
    private Action<object>? _clear;
    private Action<float, float>? _manualUpdate;
    private object? _list;

    public GameUiClock(Stellar.Application.Abstractions.IGameTypeRegistry types, IPluginLog log)
    {
        _types = types;
        _log = log;
    }

    /// <summary>Makes the prefixes installable (hot-update ready); they install on the first freeze.</summary>
    public void Arm(HarmonyGameMethodHooker hooker) => _hooks.Arm(() => Install(hooker));

    /// <summary>The clock pause started (true) or ended (false).</summary>
    public void SetPaused(bool paused)
    {
        if (paused)
        {
            _hooks.Request();
            if (!_bound || _ledger.Active) return;
            _manual = _failed = _restoredTweens = _restoredAnimators = 0;
            _ledger.Begin();
            return;
        }
        if (!_ledger.Active) return;
        _ledger.End();
        Restore();
        _log.Info($"{Tag}game UI clock: tweens switched={_ledger.TweensSwitched} (manual={_manual}) restored={_restoredTweens}, " +
                  $"animators switched={_ledger.AnimatorsSwitched} restored={_restoredAnimators}, sweeps={_ledger.Sweeps} " +
                  $"overflow={_ledger.Overflow} failed={_failed}");
    }

    /// <summary>Every paused frame (the unscaled frame driver): the due sweep, then the real-time step of the switched Manual
    /// tweens. Nothing while not paused.</summary>
    public void PausedFrame()
    {
        if (!_ledger.Active) return;
        try
        {
            if (_ledger.TakeSweep()) Sweep();
            if (_manual > 0) _manualUpdate!(0f, Time.unscaledDeltaTime);
        }
        catch (Exception ex)
        {
            if (_frameWarned) return;
            _frameWarned = true;
            _log.Warning(Tag + "game UI clock: the paused-frame step threw: " + ex.Message);
        }
    }

    internal void OnTweenPlayed() => _ledger.RequestSweep();

    internal void OnUiAnimPlaying(Il2CppObjectBase uiAnim)
    {
        if (!_ledger.Active || _animatorOf!(uiAnim) is not Il2CppObjectBase animator) return;
        if (_ledger.NoteAnimator(animator, animator.Pointer, _mode!(animator))) _setMode!(animator, UiClockLedger<object>.UnscaledMode);
    }

    private void Sweep()
    {
        _clear!(_list!);
        var list = _playing!(_list!) ?? _list!;
        var n = _count!(list);
        for (var i = 0; i < n; i++)
        {
            try
            {
                if (_item!(list, i) is not Il2CppObjectBase tween || _independent!(tween)) continue;
                if (!IsUiTarget(_target!(tween), out var target)) continue;
                if (!_ledger.NoteTween(tween, tween.Pointer, target)) continue;
                _setIndependent!(tween, true);
                if (_updateType!(tween) == ManualUpdateType) _manual++;
            }
            catch { _failed++; }
        }
    }

    // UI = the target's transform is a RectTransform (a uGUI object). A world tween's target is a plain Transform, a material,
    // a light, a camera, a value holder — or none (then nothing tells it apart, so it is left alone).
    private static bool IsUiTarget(object? target, out nint pointer)
    {
        pointer = 0;
        if (target is not Il2CppObjectBase o) return false;
        pointer = o.Pointer;
        var t = o.TryCast<Transform>() ?? o.TryCast<Component>()?.transform ?? o.TryCast<GameObject>()?.transform;
        return t is not null && t.TryCast<RectTransform>() is not null;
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
        foreach (var (h, recorded) in _ledger.Tweens)
        {
            try
            {
                var now = _target!(h) is Il2CppObjectBase t ? t.Pointer : IntPtr.Zero;
                if (!UiClockLedger<object>.RestoresTween(_independent!(h), now, recorded)) continue;
                _setIndependent!(h, false);
                _restoredTweens++;
            }
            catch { _failed++; }
        }
    }

    private void Install(HarmonyGameMethodHooker hooker)
    {
        if (Environment.GetEnvironmentVariable(EnvVar) == "0") { _log.Info($"{Tag}game UI clock OFF ({EnvVar}=0)"); return; }
        var container = _types.FindType(ContainerType);
        var uiAnim = _types.FindType(UiAnimType);
        string? why = container is null || uiAnim is null ? "Panda.ZUi types not found" : null;
        try { why ??= Bind(uiAnim!); }
        catch (Exception ex) { why = ex.Message; }
        if (why is not null)
        {
            _log.Warning($"{Tag}game windows may stop halfway while frozen (game UI clock unavailable: {why})");
            return;
        }
        _bound = true;
        UiClockPatch.Bind(this);
        var tweens = UiClockPatch.PatchAll(hooker, container!, ContainerMethods, UiClockPatch.TweenPrefix);
        var anims = UiClockPatch.PatchAll(hooker, uiAnim!, UiAnimMethods, UiClockPatch.AnimPrefix);
        _log.Info($"{Tag}game UI clock: {tweens} tween-container and {anims} UI-animator entry points patched");
    }

    // Null = everything bound; else what is missing.
    private string? Bind(Type uiAnim)
    {
        var tween = _types.FindType("DG.Tweening.Tween");
        var dotween = _types.FindType("DG.Tweening.DOTween");
        var animator = _types.FindType("UnityEngine.Animator");
        if (tween is null || dotween is null || animator is null) return "DOTween / Animator types not found";
        _animatorOf = FastAccess.Getter<object?>(StellarInterop.FindPropertyUp(uiAnim, "animator_"));
        _mode = FastAccess.Getter<int>(animator.GetProperty("updateMode"));
        _setMode = FastAccess.Setter<int>(animator.GetProperty("updateMode"));
        _target = FastAccess.Getter<object?>(StellarInterop.FindPropertyUp(tween, "target"));
        _updateType = FastAccess.Getter<int>(StellarInterop.FindPropertyUp(tween, "updateType"));
        _independent = FastAccess.Getter<bool>(StellarInterop.FindPropertyUp(tween, "isIndependentUpdate"));
        _setIndependent = FastAccess.Setter<bool>(StellarInterop.FindPropertyUp(tween, "isIndependentUpdate"));
        var playing = FindStatic(dotween, "PlayingTweens", 1);
        var manual = FindStatic(dotween, "ManualUpdate", 2);
        if (playing is null || manual is null) return "DOTween.PlayingTweens / ManualUpdate not found";
        var listType = playing.GetParameters()[0].ParameterType;
        _list = Activator.CreateInstance(listType);
        _count = FastAccess.Getter<int>(listType.GetProperty("Count"));
        _item = FastAccess.Func1<int, object?>(listType.GetMethod("get_Item", new[] { typeof(int) }));
        _clear = InstanceAction(listType.GetMethod("Clear", Type.EmptyTypes));
        _playing = StaticFunc(playing);
        _manualUpdate = StaticAction2(manual);
        return _animatorOf is null || _mode is null || _setMode is null || _target is null || _updateType is null
            || _independent is null || _setIndependent is null || _list is null || _count is null || _item is null
            || _clear is null || _playing is null || _manualUpdate is null
            ? "a DOTween / Animator member is missing"
            : null;
    }

    private static MethodInfo? FindStatic(Type t, string name, int arity)
    {
        foreach (var m in t.GetMethods(BindingFlags.Static | BindingFlags.Public))
            if (m.Name == name && m.GetParameters().Length == arity) return m;
        return null;
    }

    private static Action<object>? InstanceAction(MethodInfo? m)
    {
        if (m?.DeclaringType is null) return null;
        var o = Expression.Parameter(typeof(object), "o");
        return Expression.Lambda<Action<object>>(Expression.Call(Expression.Convert(o, m.DeclaringType), m), o).Compile();
    }

    // DOTween.PlayingTweens(List<Tween> fillable) → the filled list (or null when nothing plays).
    private static Func<object, object?> StaticFunc(MethodInfo m)
    {
        var a = Expression.Parameter(typeof(object), "a");
        var call = Expression.Call(m, Expression.Convert(a, m.GetParameters()[0].ParameterType));
        return Expression.Lambda<Func<object, object?>>(Expression.Convert(call, typeof(object)), a).Compile();
    }

    private static Action<float, float> StaticAction2(MethodInfo m)
    {
        var a = Expression.Parameter(typeof(float), "a");
        var b = Expression.Parameter(typeof(float), "b");
        return Expression.Lambda<Action<float, float>>(Expression.Call(m, a, b), a, b).Compile();
    }
}
