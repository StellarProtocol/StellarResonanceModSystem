using System;
using System.Linq.Expressions;
using System.Reflection;
using Il2CppInterop.Runtime;
using Stellar.Abstractions.Services;
using Stellar.Infrastructure.Hooks;
using UnityEngine;
namespace Stellar.Infrastructure.Game;

// GameUiClock — the install: resolve the game types, bind the accessors once, patch the entry points (first freeze only).
internal sealed partial class GameUiClock
{
    // Bound once at install (compiled accessors / class pointers, no per-call reflection lookup).
    private Func<object, object?>? _animatorOf;
    private Func<object, int>? _mode;
    private Action<object, int>? _setMode;
    private Action<float, float>? _manualUpdate;
    private IntPtr _rectTransformClass, _transformClass;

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
        var tweens = UiClockPatch.PatchContainer(hooker, container!);
        var anims = UiClockPatch.PatchUiAnim(hooker, uiAnim!);
        _log.Info($"{Tag}game UI clock: {tweens} tween-container and {anims} UI-animator entry points patched" +
                  (_diag ? $" (diagnostics ON, Tween offsets {_scan!.Describe()})" : ""));
    }

    // Null = everything bound; else what is missing.
    private string? Bind(Type uiAnim)
    {
        var tween = _types.FindType("DG.Tweening.Tween");
        var dotween = _types.FindType("DG.Tweening.DOTween");
        var manager = _types.FindType("DG.Tweening.Core.TweenManager");
        var animator = _types.FindType("UnityEngine.Animator");
        if (tween is null || dotween is null || manager is null || animator is null) return "DOTween / Animator types not found";
        _scan = UiTweenScan.TryBind(tween, manager, dotween, out var scanWhy);
        if (_scan is null) return scanWhy;
        _rectTransformClass = Il2CppClassPointerStore<RectTransform>.NativeClassPtr;
        _transformClass = Il2CppClassPointerStore<Transform>.NativeClassPtr;
        _animatorOf = FastAccess.Getter<object?>(StellarInterop.FindPropertyUp(uiAnim, "animator_"));
        _mode = FastAccess.Getter<int>(animator.GetProperty("updateMode"));
        _setMode = FastAccess.Setter<int>(animator.GetProperty("updateMode"));
        var manual = FindStatic(dotween, "ManualUpdate", 2);
        if (manual is null) return "DOTween.ManualUpdate not found";
        _manualUpdate = StaticAction2(manual);
        return _animatorOf is null || _mode is null || _setMode is null || _rectTransformClass == IntPtr.Zero
            ? "a ZUIAnim / Animator member is missing"
            : null;
    }

    private static MethodInfo? FindStatic(Type t, string name, int arity)
    {
        foreach (var m in t.GetMethods(BindingFlags.Static | BindingFlags.Public))
            if (m.Name == name && m.GetParameters().Length == arity) return m;
        return null;
    }

    private static Action<float, float> StaticAction2(MethodInfo m)
    {
        var a = Expression.Parameter(typeof(float), "a");
        var b = Expression.Parameter(typeof(float), "b");
        return Expression.Lambda<Action<float, float>>(Expression.Call(m, a, b), a, b).Compile();
    }
}
