using System;
using System.Linq.Expressions;
using System.Reflection;
using Stellar.Abstractions.Services;
using Stellar.Application.Abstractions;
namespace Stellar.Infrastructure.Game.Summons;

/// <summary>
/// Makes a summon DRAW and hides its weapon (ECS-Animation-Rukhanka.md "Absent-player ghost VISIBLE" + "Clone player",
/// Photo Studio MotionStudio.CloneShow.cs, user-validated 2026-11-18). <c>GenModelByLuaSocialData</c> and
/// <c>CloneModel(…, ECS)</c> both put the model on Unity layer 30 'Invisible' (not in the main camera's culling mask);
/// the fix copies the local player's layer (10 'Player') and render masks onto it. Streaming / attr refreshes put render
/// state back, so the summon service re-asserts the pass every 0.4 s while the summon lives. One pass, in order:
/// <c>ZModel.SetAttrGoLayer(layer)</c> · <c>ZModelHelper.SetRenderLayerMaskByRenderType(model, DEFAULT, All &amp; ~Weapon)</c>
/// (DEFAULT never touches the weapon parts) · <c>ECSModelResourceManager.SetLayer(uid, layer)</c> ·
/// <c>SetRenderLayerMask(uid, your ECS mask)</c> · then <c>SetRenderLayerMaskByRenderType(model, INVISIBLE, Weapon = 24576)</c>
/// LAST: the weapon is its own render part (WeaponR / WeaponL) with its own ECS object, so the uid-level steps on the body
/// never reach it while the by-render-type mask does. A summon made with <c>SummonOptions.ShowWeapon</c> (2.40.0) gets
/// DEFAULT on All instead and no weapon step, so its weapon draws like the body. Never
/// <c>ECSZModelGameObject.SetRenderActive</c> (throws
/// NotImplementedException). Every call is bound ONCE into a delegate (expression trees bind IL2CPP proxies fine —
/// Plugin-Performance-Rules.md §6): a pass is a few native calls and 0 B. Main thread.
/// </summary>
internal sealed class SummonVisibility
{
    private const uint AllRender = 0x3FFFFFFFu;     // EModelRenderMask.All
    private const uint WeaponRender = 24576u;       // EModelRenderMask.Weapon = WeaponR 8192 | WeaponL 16384
    private const uint BodyRender = AllRender & ~WeaponRender;
    private const int DefaultPlayerLayer = 10;      // 'Player' (ZLayerUtils.LAYER_PLAYER in release_4.7)

    private readonly IGameTypeRegistry _types;
    private Action<object, int>? _setGoLayer;
    private Action<object, uint, uint>? _setMaskByType;
    private Action<uint, int>? _ecsSetLayer;
    private Action<uint, uint>? _ecsSetMask;
    private uint _maskDefault = 1u, _maskInvisible;
    private int _layer = DefaultPlayerLayer;
    private uint _ecsMask = 1u;
    private bool _bound, _bindFailed;

    public SummonVisibility(IGameTypeRegistry types) => _types = types;

    /// <summary>Reads the local player's layer and ECS render mask (once per summon landing — cold); defaults when
    /// unreadable.</summary>
    public void TakePlayerLook(int? layer, uint? ecsMask)
    {
        _layer = layer is >= 0 ? layer.Value : DefaultPlayerLayer;
        _ecsMask = ecsMask is > 0 ? ecsMask.Value : _maskDefault;
    }

    /// <summary>One pass on a summon (see the type summary). <paramref name="showWeapon"/> (2.40.0
    /// <c>SummonOptions.ShowWeapon</c>): DEFAULT goes on All (weapon parts included) and the INVISIBLE weapon step is
    /// skipped — the same choice every pass, so the 0.4 s re-assert never flips it. False when the calls could not be
    /// bound.</summary>
    public bool Apply(object model, uint uid, bool showWeapon)
    {
        if (!Bound()) return false;
        _setGoLayer!(model, _layer);
        _setMaskByType!(model, _maskDefault, showWeapon ? AllRender : BodyRender);
        if (uid != 0)
        {
            _ecsSetLayer!(uid, _layer);
            _ecsSetMask!(uid, _ecsMask);
        }
        if (!showWeapon) _setMaskByType(model, _maskInvisible, WeaponRender);
        return true;
    }

    private bool Bound()
    {
        if (_bound) return true;
        if (_bindFailed) return false;
        try { Bind(); _bound = true; }
        catch { _bindFailed = true; }
        return _bound;
    }

    private void Bind()
    {
        var model = Need(_types.FindType(SummonModelCalls.ModelType), "ZModel");
        var helper = Need(_types.FindType("Panda.ZGame.ZModelHelper"), "ZModelHelper");
        var res = Need(_types.FindType(SummonModelCalls.ResMgrType), "ECSModelResourceManager");
        var goLayer = Need(StellarInterop.FindMethod(model, "SetAttrGoLayer", 1), "ZModel.SetAttrGoLayer");
        var o = Expression.Parameter(typeof(object), "o");
        var layer = Expression.Parameter(typeof(int), "layer");
        _setGoLayer = Expression.Lambda<Action<object, int>>(
            Expression.Call(Expression.Convert(o, goLayer.DeclaringType!), goLayer, Expression.Convert(layer, goLayer.GetParameters()[0].ParameterType)),
            o, layer).Compile();
        var byType = Need(StellarInterop.FindMethod(helper, "SetRenderLayerMaskByRenderType", 3), "SetRenderLayerMaskByRenderType");
        var bp = byType.GetParameters();
        var mask = Expression.Parameter(typeof(uint), "mask");
        var part = Expression.Parameter(typeof(uint), "part");
        _setMaskByType = Expression.Lambda<Action<object, uint, uint>>(
            Expression.Call(byType, Expression.Convert(o, bp[0].ParameterType), Expression.Convert(mask, bp[1].ParameterType),
                Expression.Convert(part, bp[2].ParameterType)), o, mask, part).Compile();
        _ecsSetLayer = (Action<uint, int>)Delegate.CreateDelegate(typeof(Action<uint, int>), Need(Static(res, "SetLayer", typeof(int)), "SetLayer(uint,int)"));
        _ecsSetMask = (Action<uint, uint>)Delegate.CreateDelegate(typeof(Action<uint, uint>), Need(Static(res, "SetRenderLayerMask", typeof(uint)), "SetRenderLayerMask(uint,uint)"));
        // Static readonly data surfaces as PROPERTIES under Il2CppInterop; INVISIBLE may legitimately be 0.
        var utils = Need(_types.FindType("Panda.Utility.ZRenderingLayerUtils"), "ZRenderingLayerUtils");
        _maskDefault = Need(StaticUInt(utils, "RENDERING_LAYER_MASK_DEFAULT"), "RENDERING_LAYER_MASK_DEFAULT");
        _maskInvisible = Need(StaticUInt(utils, "RENDERING_LAYER_MASK_INVISIBLE"), "RENDERING_LAYER_MASK_INVISIBLE");
    }

    private static MethodInfo? Static(Type t, string name, Type second)
    {
        foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            if (m.Name == name && m.GetParameters() is { Length: 2 } ps && ps[0].ParameterType == typeof(uint) && ps[1].ParameterType == second) return m;
        return null;
    }

    private static uint? StaticUInt(Type t, string name)
    {
        const BindingFlags f = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.FlattenHierarchy;
        return (t.GetProperty(name, f)?.GetValue(null) ?? t.GetField(name, f)?.GetValue(null)) is uint u ? u : null;
    }

    private static T Need<T>(T? value, string what) where T : class => value ?? throw new MissingMemberException(what);

    private static uint Need(uint? value, string what) => value ?? throw new MissingMemberException(what);
}
