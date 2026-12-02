using System;
using System.Globalization;
using System.Reflection;
using Stellar.Abstractions.Services;
using Stellar.Application.Abstractions;
namespace Stellar.Infrastructure.Game.Summons;

/// <summary>
/// <c>ISummoned.PlayIdle</c>: hands a summon's body back to the game's standing idle after a plugin laid its own clip on
/// it. A summon is a bare model (<c>CloneModel</c>, no <c>ZEntity</c>): <c>AnimComp.PlayCurrentState</c> and
/// <c>PlayBaseState(EIdle)</c> both return "ok" and change nothing (live 2026-12-02, ECS-Animation-Rukhanka.md "Stop on a
/// Clone player / monster"), so the idle clip is played on body layer 0 ourselves — Photo Studio's take-3 base-idle
/// fallback: the game's own <c>as_f_base_idle</c> / <c>as_m_base_idle</c> blob (the shared clip cache a same-body model
/// idles on), picked by the summon's gender, through
/// <c>ECSModelResourceManager.PlayClip(uid, layer 0, blob, fade 0.25, normT 0, speed 1, weight 1, mask −1, normEnd 1)</c>.
/// The idle flags carry "looped", so speed 1 loops it. Both clips are <c>LoadClip</c>ed when the first summon lands and
/// HELD for the session (never released: the pointer must stay live for every later PlayIdle; a few hundred KB).
/// <c>LoadClip</c> returns a <c>UniTask</c>: never awaited — its <c>Status</c> is polled on the framework tick
/// (<see cref="Tick"/>, only while a load is pending) and <c>GetAwaiter().GetResult()</c> called exactly once (no
/// continuation → no native→managed callback). The exact landing-snapshot of take 2–4 (raw ECS chunk reads of the L0
/// clip pointer) is NOT ported: the framework has no raw ECS reader — the gendered base idle is the same blob for a
/// player body. Cold. Main thread.
/// </summary>
internal sealed class SummonIdleClips
{
    private const float IdleFade = 0.25f;   // the fade the game's own idle state shows on a landed clone
    private const float LoadTimeoutMs = 10_000f;
    private static readonly string[] Names = { "as_m_base_idle", "as_f_base_idle" };   // [gender − 1]

    private readonly IGameTypeRegistry _types;
    private readonly object?[] _held = new object?[2];       // ExternalBlobPtr<AnimationClipBlob> wrappers
    private readonly object?[] _pending = new object?[2];    // UniTask<ExternalBlobPtr<…>> wrappers
    private readonly long[] _deadline = new long[2];
    private MethodInfo? _load, _play, _fsFromString, _rent;
    private bool _resolved, _failed;

    public SummonIdleClips(IGameTypeRegistry types) => _types = types;

    /// <summary>True while a load is pending (the backend tick polls only then).</summary>
    public bool Loading => _pending[0] is not null || _pending[1] is not null;

    /// <summary>Starts loading the idle clips not held or loading yet. Cold (a summon landed).</summary>
    public void Ensure(long nowMs)
    {
        if (!Resolve()) return;
        for (var i = 0; i < Names.Length; i++)
        {
            if (_held[i] is not null || _pending[i] is not null) continue;
            var cancel = _rent?.Invoke(null, null);
            var name = _fsFromString!.Invoke(null, new object[] { Names[i] });
            _pending[i] = _load!.Invoke(null, new[] { name, cancel });
            _deadline[i] = nowMs + (long)LoadTimeoutMs;
        }
    }

    /// <summary>Polls the pending loads (Status; GetResult once when done). Returns a log line on a finished load.</summary>
    public string? Tick(long nowMs)
    {
        string? line = null;
        for (var i = 0; i < Names.Length; i++)
        {
            if (_pending[i] is not { } task) continue;
            var status = Convert.ToInt32(Prop(task, "Status"), CultureInfo.InvariantCulture);
            if (status == 0)   // Pending
            {
                if (nowMs < _deadline[i]) continue;
                _pending[i] = null;
                line = Names[i] + ": LoadClip still pending after 10 s — dropped (PlayIdle stays unavailable for this body)";
                continue;
            }
            _pending[i] = null;
            try { _held[i] = Call(Call(task, "GetAwaiter"), "GetResult"); }
            catch (Exception ex) { line = Names[i] + ": LoadClip failed: " + (ex.InnerException ?? ex).Message; continue; }
            line = Names[i] + (_held[i] is null ? ": LoadClip returned nothing" : ": held");
        }
        return line;
    }

    /// <summary>Plays the held base idle of <paramref name="gender"/> (1 male / 2 female) on body layer 0 of
    /// <paramref name="uid"/>; false when not held yet.</summary>
    public bool Play(uint uid, int gender)
    {
        if (uid == 0 || !_resolved || _held[gender == 2 ? 1 : 0] is not { } clip) return false;
        _play!.Invoke(null, new object?[] { uid, (ushort)0, clip, IdleFade, 0f, 1f, 1f, -1, 1f });
        return true;
    }

    private bool Resolve()
    {
        if (_resolved) return true;
        if (_failed || _types.FindType(SummonModelCalls.ResMgrType) is not { } res) return false;
        try
        {
            _load = Static(res, "LoadClip", 2, "FixedString128Bytes") ?? throw new MissingMethodException("LoadClip");
            _play = Static(res, "PlayClip", 9, "UInt32") ?? throw new MissingMethodException("PlayClip");
            var fs = Elem(_load.GetParameters()[0].ParameterType);
            foreach (var m in fs.GetMethods(BindingFlags.Public | BindingFlags.Static))
                if (m.Name == "op_Implicit" && m.ReturnType == fs && m.GetParameters() is { Length: 1 } ps && ps[0].ParameterType == typeof(string))
                    _fsFromString = m;
            if (_fsFromString is null) throw new MissingMethodException("FixedString128Bytes(string)");
            // ZCancelSource.Rent(): the pooled source the game's own callers pass; never cancelled by us (null when absent).
            _rent = Elem(_load.GetParameters()[1].ParameterType).GetMethod("Rent", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            _resolved = true;
        }
        catch { _failed = true; }
        return _resolved;
    }

    private static MethodInfo? Static(Type t, string name, int argc, string firstType)
    {
        foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            if (m.Name == name && m.GetParameters() is { } ps && ps.Length == argc && Elem(ps[0].ParameterType).Name == firstType) return m;
        return null;
    }

    // `in` / `ref` parameters arrive as ByRef types: the element is what is built and compared.
    private static Type Elem(Type t) => t.IsByRef ? t.GetElementType()! : t;

    private static object? Prop(object o, string name) => StellarInterop.FindPropertyUp(o.GetType(), name)?.GetValue(o);

    private static object? Call(object? o, string name) =>
        o is null ? null : StellarInterop.FindMethod(o.GetType(), name, 0)?.Invoke(o, null);
}
