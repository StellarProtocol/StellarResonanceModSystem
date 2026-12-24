using System;
using System.Linq.Expressions;
using System.Reflection;
using Stellar.Wire;

namespace Stellar.Infrastructure.Game;

/// <summary>
/// Reflection bootstrap + live-read plumbing for <see cref="EntityVitalsService"/>. Split out so the
/// main file stays under the analyzer's file-size gate. Mirrors <see cref="EntityTransformsService"/>'s
/// bootstrap shape (I-1: guard is handle-presence, not a permanent bool, so a failed attempt on a
/// not-yet-loaded hot-update assembly retries next call).
/// </summary>
internal sealed partial class EntityVitalsService
{
    // -------------------------------------------------------------------------
    // Bootstrap
    // -------------------------------------------------------------------------

    private void EnsureResolved()
    {
        if (_mgrInstanceProperty is not null && _getEntityMethod is not null
            && _readHp is not null && _readMaxHp is not null && _readIsBoss is not null)
        {
            return;
        }
        try { TryResolveHandles(); }
        catch { /* leave unresolved — retries next call */ }
    }

    private void TryResolveHandles()
    {
        var mgrType = _typeRegistry.FindType(ManagerTypeName);
        var entityType = _typeRegistry.FindType(EntityTypeName);
        var attrEnumType = _typeRegistry.FindType(AttrEnumTypeName);
        if (mgrType is null || entityType is null || attrEnumType is null) return;

        var instanceProp = FindSingletonInstanceProperty(mgrType);
        var getEntity = mgrType.GetMethod("GetEntity", AnyInstance, binder: null, types: new[] { typeof(long) }, modifiers: null);
        var getAttrLong = FindGetAttrLongMethod(entityType, attrEnumType);
        var isBossProp = entityType.GetProperty("IsBoss", AnyInstance);
        if (instanceProp is null || getEntity is null || getAttrLong is null || isBossProp is null) return;

        // Bound ONCE into typed delegates (Plugin-Performance-Rules §2): the per-read path then calls
        // GetAttr<long>/IsBoss with no object[] and no boxed return. The EAttrType ids are boxed once
        // here as compile-time constants of the expression. Never GetAttr<object> (§3 — System.Object has
        // no IL2CPP class pointer; it throws every call).
        var readHp = BindGetAttrLong(getAttrLong, Enum.ToObject(attrEnumType, AttrTypeIds.AttrHp));
        var readMaxHp = BindGetAttrLong(getAttrLong, Enum.ToObject(attrEnumType, AttrTypeIds.AttrMaxHp));
        var readIsBoss = FastAccess.Getter<bool>(isBossProp);
        if (readHp is null || readMaxHp is null || readIsBoss is null) return;

        // Resolved in the SAME deterministic pass as the core handles above, NOT independently retried —
        // EnsureResolved's guard only checks the core set, so once those resolve this method stops being
        // called again and a handle missed here (mgrType resolved, but e.g. IsEntityExist's signature
        // didn't match) never gets a second attempt. That's fine for IsEntityExist/IsEntityActive
        // specifically: MANDATORY for IsLive to ever return true (I3), so a partial failure here is
        // permanent and surfaces as the tap staying inert + DiagLivenessGateMissing's one-shot warning —
        // not a silent degrade. The watcher pair stays genuinely optional either way.
        _isEntityExistMethod ??= mgrType.GetMethod("IsEntityExist", AnyInstance, binder: null, types: new[] { typeof(long) }, modifiers: null);
        _isEntityActiveMethod ??= mgrType.GetMethod("IsEntityActive", AnyInstance, binder: null, types: new[] { typeof(long) }, modifiers: null);
        _bindWatcherMethod ??= FindBindWatcherMethod(mgrType);
        _unbindWatcherMethod ??= FindUnbindWatcherMethod(mgrType);

        // Publish the CORE handles together so EnsureResolved's guard stays coherent.
        _mgrInstanceProperty = instanceProp;
        _getEntityMethod = getEntity;
        _readIsBoss = readIsBoss;
        _readHp = readHp;
        _readMaxHp = readMaxHp;
    }

    // ZEntity.GetAttr<T>(EAttrType attrType, bool checkInherit = true), closed over long — the exact read
    // TargetLens proves in game (TargetInfoTracker / NearbyMonsterTracker). AttrHp/AttrMaxHp are Int64
    // attrs: the attr store is type-tagged, so a GetAttr<int> on them would read 0. Matched by parameter
    // TYPES (the dump has several GetAttr<T> overloads: uint / EAttrLocalType / EAttrModelType /
    // EAttrPackType). internal static for direct unit coverage with plain C# test doubles.
    internal static MethodInfo? FindGetAttrLongMethod(Type entityType, Type attrEnumType)
    {
        foreach (var m in entityType.GetMethods(BindingFlags.Public | BindingFlags.Instance))
        {
            if (m.Name != "GetAttr" || !m.IsGenericMethodDefinition) continue;
            var ps = m.GetParameters();
            if (ps.Length == 2 && ps[0].ParameterType == attrEnumType && ps[1].ParameterType == typeof(bool))
            {
                try { return m.MakeGenericMethod(typeof(long)); }
                catch { return null; }
            }
        }
        return null;
    }

    // Compiles `o => ((ZEntity)o).GetAttr<long>(attr, true)` with the boxed enum as a constant — no
    // per-call allocation. If compilation fails, falls back to MethodInfo.Invoke over ONE captured args
    // array (safe to reuse: main-thread only, and it holds only the enum box + bool — never the entity,
    // which is the call target). That fallback allocates a boxed long per call, the same cost TargetLens
    // accepts. internal static for unit coverage.
    internal static Func<object, long>? BindGetAttrLong(MethodInfo? getAttrLong, object attrBox)
    {
        if (getAttrLong is null || getAttrLong.DeclaringType is null) return null;
        var ps = getAttrLong.GetParameters();
        if (ps.Length != 2 || getAttrLong.ReturnType != typeof(long)) return null;
        try
        {
            var o = Expression.Parameter(typeof(object), "o");
            var call = Expression.Call(
                Expression.Convert(o, getAttrLong.DeclaringType),
                getAttrLong,
                Expression.Constant(attrBox, ps[0].ParameterType),
                Expression.Constant(true));
            return Expression.Lambda<Func<object, long>>(call, o).Compile();
        }
        catch
        {
            var args = new object[] { attrBox, true };
            return o => getAttrLong.Invoke(o, args) is long v ? v : 0L;
        }
    }

    private static MethodInfo? FindBindWatcherMethod(Type mgrType)
    {
        foreach (var m in mgrType.GetMethods(AnyInstance))
        {
            if (m.Name != "BindEntityLuaAttrWatcher") continue;
            var ps = m.GetParameters();
            if (ps.Length == 3 && ps[0].ParameterType == typeof(long)) return m;
        }
        return null;
    }

    private static MethodInfo? FindUnbindWatcherMethod(Type mgrType)
    {
        foreach (var m in mgrType.GetMethods(AnyInstance))
        {
            if (m.Name != "UnbindEntityLuaAttrWater") continue;
            var ps = m.GetParameters();
            if (ps.Length == 2 && ps[0].ParameterType == typeof(long)) return m;
        }
        return null;
    }

    private static PropertyInfo? FindSingletonInstanceProperty(Type tMgr)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type? singletonOpen;
            try { singletonOpen = assembly.GetType("ZUtil.ZSingleton`1", throwOnError: false); }
            catch { continue; }
            if (singletonOpen is null) continue;
            try
            {
                var closed = singletonOpen.MakeGenericType(tMgr);
                var prop = closed.GetProperty("Instance", AnyStatic);
                if (prop is not null) return prop;
            }
            catch { /* try next assembly */ }
        }
        return null;
    }

    // -------------------------------------------------------------------------
    // Live read
    // -------------------------------------------------------------------------

    // I3 review fix: IsEntityExist/IsEntityActive used to be "optional, nice-to-have" — if neither
    // handle resolved, the OLD code fell through to `return true`, i.e. an UNGATED GetEntity/
    // reflected-read on every call. That's exactly the native-crash class docs/il2cpp-probing-safety.md
    // warns about (a live IL2CPP deref with no liveness gate). The liveness gate is now MANDATORY:
    // unresolved handles means the whole native tap stays inert (TryGetBlood/IsBoss return false)
    // until both resolve, logged once so the degraded state is visible without STELLAR_DIAGNOSTICS.
    private bool IsLive(long uuid)
    {
        if (_mgrInstanceProperty is null) return false;
        if (_isEntityExistMethod is null || _isEntityActiveMethod is null)
        {
            DiagLivenessGateMissing();
            return false;
        }
        try
        {
            var mgr = _mgrInstanceProperty.GetValue(null);
            if (mgr is null) return false;
            if (_isEntityExistMethod.Invoke(mgr, new object[] { uuid }) is false) return false;
            if (_isEntityActiveMethod.Invoke(mgr, new object[] { uuid }) is false) return false;
            return true;
        }
        catch { return false; }
    }

    private object? ResolveEntity(long uuid)
    {
        if (_mgrInstanceProperty is null || _getEntityMethod is null) return null;
        try
        {
            var mgr = _mgrInstanceProperty.GetValue(null);
            return mgr is null ? null : _getEntityMethod.Invoke(mgr, new object[] { uuid });
        }
        catch { return null; }
    }

    // Game patch v1.0.46838.0: replaces BossBloodUtil.ConversionBloodLogicDataToViewData, whose
    // BossBloodLogicData struct grew (Blood/Shield/Rainbow/Stage enum/BloodPercent/curHp/maxHp) and whose
    // Nullable<struct> return read BloodPercent as garbage across Il2CppInterop for every entity (log:
    // raw=1.4E-38) — so TryGetBlood never produced a native value. HP is now read straight off the live
    // entity's own attrs, the read TargetLens already proves in game.
    //
    // Bounded to BOSSES (IsBoss): the old conversion only ever produced data for bosses, which is what
    // kept TryGetBlood's watcher/cache to a handful of ids even though it's called for every sampled
    // entity. A non-boss answers "no observation" here, so it never reaches SetCache/TrackForWatcher.
    // Returns true with percent=0 for a live boss at 0 HP (TryGetBlood's 0%-suppression handles it).
    private bool TryReadLive(long uuid, out int percent, out long hp, out long maxHp)
    {
        percent = 0;
        hp = 0;
        maxHp = 0;
        if (_readHp is null || _readMaxHp is null || _readIsBoss is null) return false;
        if (!IsLive(uuid)) return false;
        var entity = ResolveEntity(uuid);
        if (entity is null) return false;
        try
        {
            if (!_readIsBoss(entity)) return false;
            hp = _readHp(entity);
            maxHp = _readMaxHp(entity);
        }
        catch { return false; }
        return TryComputePercent(hp, maxHp, out percent);
    }

    // Pure HP → whole percent (0..100). maxHp <= 0 = no observation (attr not synced yet). A boss that
    // still has HP never reports 0: 0 is reserved for death / non-observation (TryGetBlood suppresses
    // it), so a sub-0.5% sliver rounds UP to 1 instead of reading as a kill. internal for unit coverage.
    internal static bool TryComputePercent(long hp, long maxHp, out int percent)
    {
        percent = 0;
        if (maxHp <= 0) return false;
        if (hp <= 0) return true;
        var p = (int)Math.Round(100.0 * hp / maxHp, MidpointRounding.AwayFromZero);
        percent = p < 1 ? 1 : p > 100 ? 100 : p;
        return true;
    }
}
