using System;
using System.Reflection;
using Il2CppInterop.Runtime.InteropTypes;
using Stellar.Abstractions.Services;
namespace Stellar.Infrastructure.Game.Posing;

/// <summary>The model's ECS animation controller (<c>AnimComp</c> → <c>ECSAnimComp.controller_</c>) and its layer speed —
/// diagnostics only (the frozen re-pose readout, at most ten ticks per pick), so the cast goes through one
/// <c>MethodInfo.Invoke</c>. Main thread.</summary>
internal sealed partial class PoseModelCalls
{
    private Func<object, object?>? _ctlOf;
    private Func<object, float>? _ctlSpeed;
    private MethodInfo? _castEcs;
    private bool _ctlTried;

    /// <summary>The controller (native pointer) and its <c>Speed</c>; false when gone or unreadable. Never throws.</summary>
    public bool ReadController(object m, out nint controller, out float speed)
    {
        controller = 0;
        speed = float.NaN;
        try
        {
            if (!ResolveFast() || !IsLiveFast(m) || !ResolveController() || _animComp!(m) is not { } comp) return false;
            if (_castEcs!.Invoke(comp, null) is not { } ecs || _ctlOf!(ecs) is not Il2CppObjectBase ctl) return false;
            controller = ctl.Pointer;
            speed = _ctlSpeed!(ctl);
            return true;
        }
        catch { return false; }
    }

    private bool ResolveController()
    {
        if (_ctlTried) return _ctlSpeed is not null;
        _ctlTried = true;
        var ecs = _types.FindType(GameFreezeBackend.EcsAnimCompType);
        var ctlType = _types.FindType(GameFreezeBackend.AnimControllerType);
        if (ecs is null || ctlType is null) return false;
        _ctlOf = FastAccess.Getter<object?>(StellarInterop.FindPropertyUp(ecs, "controller_"));
        _castEcs = typeof(Il2CppObjectBase).GetMethod(nameof(Il2CppObjectBase.TryCast))?.MakeGenericMethod(ecs);
        var speed = FastAccess.Getter<float>(StellarInterop.FindPropertyUp(ctlType, "Speed"));
        if (_ctlOf is null || _castEcs is null || speed is null) return false;
        _ctlSpeed = speed;   // set last: the "readable" sentinel
        return true;
    }
}
