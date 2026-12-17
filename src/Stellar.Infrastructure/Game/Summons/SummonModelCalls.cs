using System;
using System.Reflection;
using Il2CppInterop.Runtime.InteropTypes;
using Stellar.Abstractions.Services;
using Stellar.Application.Abstractions;
using UnityEngine;
namespace Stellar.Infrastructure.Game.Summons;

/// <summary>Whether the social-data helper model finished loading.</summary>
internal enum HelperLoad { Pending, Loaded, Error }

/// <summary>
/// The model calls of a summon build (ECS-Animation-Rukhanka.md "Absent-player ghost" / "Clone player", Photo Studio
/// MotionStudio.Ghost.cs + Anim.cs, in-game validated 2026-11-18):
/// <list type="bullet">
/// <item>the Lua readback is an <c>Il2CppSystem.Object</c> → <see cref="AsModel"/> TryCasts it to <c>ZModel</c> (a method
/// invoked on the bare wrapper would not match its declaring type);</item>
/// <item>the helper (classic <c>ZModelHuman</c>) is ready on <c>Loaded</c>, failed on <c>LoadErr</c>;</item>
/// <item><see cref="Clone"/> = <c>ZModelManager.CloneModel(src, preCreate, null, EModelLod 1, isManualUpdate false,
/// EModelCreator.ECS = 2)</c> — the ECS twin our animation and posing routes can drive;</item>
/// <item>the pre-create step (run synchronously inside <c>CloneModel</c>, before <c>ZModel.Create</c>) calls
/// <c>SetLuaAttrLookAtEnable(true)</c> on the new model, exactly as the game's <c>CloneModelForPhoto</c> does: a model
/// with no ZEntity host gets its look-at component's <c>Enabled</c> decided ONCE in <c>AnimLookAtCompBase.OnCreate</c>
/// (InModelTalk || cutscene || camera scene || LookAtData.Enable), and nothing turns it on later — without this the
/// summon's head / eyes ignore every look-at call (Face-Expression-Animation.md). The delegate is built once in
/// <see cref="Bind"/> and kept for the session; when it cannot be built the twin is still cloned, without look-at;</item>
/// <item>the twin is ready when it has an <c>ECSUid</c>, a mesh with vertices and the rig answers
/// <c>ECSModelResourceManager.HasTransform(uid, "Hip_J")</c> (the photo copies' test: a clip sent earlier never showed);</item>
/// <item>recycle: <c>RecycleModel</c> for our C# clone, <c>RecycleModelByLua</c> for the Lua-made helper (photo mode's own
/// Lua-model recycle, camerasys_member_data.lua:685).</item>
/// </list>
/// Cold: every call runs only during the second or so a build is loading, or on a release. Main thread.
/// </summary>
internal sealed class SummonModelCalls
{
    internal const string ModelType = "Panda.ZGame.ZModel";
    internal const string ModelMgrType = "Panda.ZGame.ZModelManager";
    internal const string EcsGoType = "Panda.ZGame.ECSZModelGameObject";
    internal const string ResMgrType = "ECSModel.ECSModelResourceManager";
    private const BindingFlags Inst = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly MethodInfo GuardMethod =
        typeof(SummonModelCalls).GetMethod(nameof(Guard), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly object[] TrueArg = { true };

    private readonly IGameTypeRegistry _types;
    private readonly Action<string> _warn;
    private readonly SingletonAccess _mgr = new();
    private Type? _model, _ecsGo;
    private MethodInfo? _tryCastModel, _tryCastEcs, _clone, _recycle, _recycleLua, _hasTransform, _getMesh, _lookEnable;
    private PropertyInfo? _loaded, _loadErr, _goComp, _goObj, _ecsUid;
    private object?[]? _cloneArgs;
    // The pre-create callback: managed body + its IL2CPP Action<ZModel>. Both held for the session — the native side
    // only keeps a GC handle while CloneModel runs, and one delegate serves every clone (never built per clone).
    private Delegate? _preCreateManaged;
    private object? _preCreateNative;
    private bool _resolved, _failed, _preCreateWarned;

    public SummonModelCalls(IGameTypeRegistry types, Action<string> warn)
    {
        _types = types;
        _warn = warn;
    }

    /// <summary>The interop object as a <c>ZModel</c> (null when it is not one, or gone).</summary>
    public object? AsModel(object? o)
    {
        if (o is not Il2CppObjectBase { WasCollected: false } b || !Resolve()) return null;
        return _model!.IsInstanceOfType(o) ? o : _tryCastModel!.Invoke(b, null);
    }

    public HelperLoad HelperState(object helper)
    {
        if (!Resolve()) return HelperLoad.Error;
        if (_loadErr?.GetValue(helper) is true) return HelperLoad.Error;
        return _loaded?.GetValue(helper) is true ? HelperLoad.Loaded : HelperLoad.Pending;
    }

    /// <summary>The ECS twin of a loaded helper (null when the game made none).</summary>
    public object? Clone(object helper)
    {
        if (!Resolve() || _mgr.Get() is not { } mgr) return null;
        _cloneArgs![0] = helper;
        try { return AsModel(_clone!.Invoke(mgr, _cloneArgs)); }
        finally { _cloneArgs[0] = null; }
    }

    /// <summary>The ECS twin's uid once it is drawable: uid, mesh vertices and the Hip_J bone; 0 while loading.</summary>
    public uint ReadyUid(object clone)
    {
        var uid = Uid(clone, out var ecs);
        if (uid == 0 || ecs is null) return 0;
        if (_getMesh!.Invoke(ecs, null) is not Mesh { vertexCount: > 0 }) return 0;
        return _hasTransform!.Invoke(null, new object[] { uid, "Hip_J" }) is true ? uid : 0;
    }

    /// <summary>The model's ECS uid (0 = not an ECS model or not created yet) and its ECS game object.</summary>
    public uint Uid(object model, out object? ecs)
    {
        ecs = null;
        if (!Resolve() || _goComp!.GetValue(model) is not Il2CppObjectBase comp) return 0;
        if (_goObj!.GetValue(comp) is not Il2CppObjectBase go) return 0;
        ecs = _ecsGo!.IsInstanceOfType(go) ? go : _tryCastEcs!.Invoke(go, null);
        return ecs is not null && _ecsUid!.GetValue(ecs) is uint u ? u : 0;
    }

    /// <summary>The model's Unity layer (<c>ModelGoComp.Layer</c>); null when unreadable. Cold (once per summon start).</summary>
    public int? GoLayer(object model) =>
        Resolve() && _goComp!.GetValue(model) is { } comp && StellarInterop.FindPropertyUp(comp.GetType(), "Layer")?.GetValue(comp) is int l ? l : null;

    /// <summary>An ECS game object's <c>renderingLayerMask_</c>; null when unreadable. Cold.</summary>
    public static uint? EcsMask(object ecs) =>
        StellarInterop.FindPropertyUp(ecs.GetType(), "renderingLayerMask_")?.GetValue(ecs) is uint m ? m : null;

    /// <summary>Recycles a model: our C# clone with <c>RecycleModel</c>, the Lua-made helper with <c>RecycleModelByLua</c>.</summary>
    public void Recycle(object model, bool byLua)
    {
        if (!Resolve() || _mgr.Get() is not { } mgr || model is not Il2CppObjectBase { WasCollected: false }) return;
        (byLua ? _recycleLua! : _recycle!).Invoke(mgr, new[] { model });
    }

    private bool Resolve()
    {
        if (_resolved) return true;
        if (_failed) return false;
        _model = _types.FindType(ModelType);
        _ecsGo = _types.FindType(EcsGoType);
        var mgr = _types.FindType(ModelMgrType);
        var res = _types.FindType(ResMgrType);
        if (_model is null || _ecsGo is null || mgr is null || res is null || !_mgr.Resolve(mgr)) return false;   // not loaded yet: retried
        try { Bind(mgr, res); _resolved = true; }
        catch { _failed = true; }   // a game build without one of these: summons stay unavailable (StartBuild fails)
        return _resolved;
    }

    private void Bind(Type mgr, Type res)
    {
        var tryCast = typeof(Il2CppObjectBase).GetMethod(nameof(Il2CppObjectBase.TryCast))!;
        _tryCastModel = tryCast.MakeGenericMethod(_model!);
        _tryCastEcs = tryCast.MakeGenericMethod(_ecsGo!);
        _clone = Need(StellarInterop.FindMethod(mgr, "CloneModel", 6), "ZModelManager.CloneModel(6)");
        _recycle = Need(FindOneArg(mgr, "RecycleModel", _model!), "ZModelManager.RecycleModel");
        _recycleLua = Need(StellarInterop.FindMethod(mgr, "RecycleModelByLua", 1), "ZModelManager.RecycleModelByLua");
        _hasTransform = Need(FindStatic(res, "HasTransform", typeof(uint), typeof(string)), "HasTransform(uint,string)");
        _loaded = StellarInterop.FindPropertyUp(_model, "Loaded");
        _loadErr = StellarInterop.FindPropertyUp(_model, "LoadErr");
        _goComp = Need(StellarInterop.FindPropertyUp(_model, "ModelGoComp"), "ZModel.ModelGoComp");
        _goObj = Need(StellarInterop.FindPropertyUp(_goComp.PropertyType, "ModelGameObject"), "ModelGoComp.ModelGameObject");
        _ecsUid = Need(StellarInterop.FindPropertyUp(_ecsGo, "ECSUid"), "ECSZModelGameObject.ECSUid");
        _getMesh = Need(StellarInterop.FindMethod(_ecsGo, "GetMesh", 0), "ECSZModelGameObject.GetMesh");
        var ps = _clone.GetParameters();
        _cloneArgs = new object?[] { null, BindPreCreate(ps[1].ParameterType), null, Enum.ToObject(Elem(ps[3].ParameterType), 1), false, Enum.ToObject(Elem(ps[5].ParameterType), 2) };
    }

    // CloneModel's preCreateFunc (an interop Il2CppSystem.Action<ZModel>) that turns look-at on before ZModel.Create.
    // Optional: null (and one log line) when the game build lacks SetLuaAttrLookAtEnable(bool) or the conversion fails,
    // so a summon still builds — only its head / eyes stay still, as before this fix.
    private object? BindPreCreate(Type il2cppAction)
    {
        try
        {
            _lookEnable = FindOneArg(_model!, "SetLuaAttrLookAtEnable", typeof(bool));
            if (_lookEnable is null || !il2cppAction.IsGenericType) throw new MissingMemberException("ZModel.SetLuaAttrLookAtEnable(bool)");
            var lookEnable = _lookEnable;
            Action<object> body = m => lookEnable.Invoke(m, TrueArg);
            _preCreateManaged = (Delegate)GuardMethod.MakeGenericMethod(il2cppAction.GetGenericArguments()[0])
                .Invoke(null, new object[] { body, (Action<Exception>)OnPreCreateThrew })!;
            _preCreateNative = il2cppAction.GetMethod("op_Implicit", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { _preCreateManaged.GetType() }, null)?.Invoke(null, new object[] { _preCreateManaged })
                ?? throw new MissingMethodException(il2cppAction.Name + ".op_Implicit");
            return _preCreateNative;
        }
        catch (Exception ex)
        {
            _warn($"summon look-at pre-create unavailable (summons will not follow look-at): {ex.GetType().Name}: {ex.Message}");
            _preCreateManaged = null;
            return null;
        }
    }

    private void OnPreCreateThrew(Exception ex)
    {
        if (_preCreateWarned) return;
        _preCreateWarned = true;
        _warn($"summon look-at pre-create threw: {ex.GetType().Name}: {ex.Message}");
    }

    /// <summary>A <see cref="Action{T}"/> that runs <paramref name="body"/> and hands any exception to
    /// <paramref name="onError"/> — a managed exception must never unwind into the native CloneModel that invoked it.</summary>
    internal static Action<T> Guard<T>(Action<object> body, Action<Exception> onError) => value =>
    {
        try { body(value!); }
        catch (Exception ex) { onError(ex); }
    };

    private static T Need<T>(T? value, string what) where T : class => value ?? throw new MissingMemberException(what);

    private static Type Elem(Type t) => t.IsByRef ? t.GetElementType()! : t;

    // Name + one parameter that takes a ZModel (Framework-Interop-Foundation.md: match by parameter TYPE, not name alone).
    private static MethodInfo? FindOneArg(Type t, string name, Type arg)
    {
        foreach (var m in t.GetMethods(Inst))
            if (m.Name == name && m.GetParameters() is { Length: 1 } ps && ps[0].ParameterType.IsAssignableFrom(arg)) return m;
        return null;
    }

    private static MethodInfo? FindStatic(Type t, string name, Type a, Type b)
    {
        foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            if (m.Name == name && m.GetParameters() is { Length: 2 } ps && ps[0].ParameterType == a && ps[1].ParameterType == b) return m;
        return null;
    }
}
