using System;
using System.Globalization;
using System.Reflection;
using System.Text;
using Stellar.Abstractions.Services;
using Stellar.Application.Abstractions;
namespace Stellar.Infrastructure.Game.Summons;

/// <summary>
/// Runs <see cref="SummonLua"/> through the game's VM: compiles the chunk once (again after a Lua reset drops it), starts
/// requests with one-line DoStrings, and takes parked answers back — a result string (cleared on read) and the parked
/// model as its C# object through <c>LuaState.mainState.get_Item(string)</c> (tolua hands a userdata back as the wrapped
/// object; <c>ILua</c> has no object read — the path Photo Studio's Clone player proved). Reading the model clears the
/// global: the caller owns the model from then on. Cold: only while a request is pending. Main thread.
/// </summary>
internal sealed class SummonLuaBridge
{
    // A Lua number holds integers exactly up to 2^53; a bigger char id would be rounded in the literal.
    private const long MaxExactLuaInt = 1L << 53;

    private readonly ILua _lua;
    private readonly IGameTypeRegistry _types;
    private MethodInfo? _getItem;
    private Type? _stateType;
    private long _serial;

    public SummonLuaBridge(ILua lua, IGameTypeRegistry types)
    {
        _lua = lua;
        _types = types;
    }

    public bool Ready => _lua.Ready;

    /// <summary>Starts a search (its answer lands in <see cref="SummonLua.FindResult"/>); false when Lua is not ready.</summary>
    public bool Find(string text)
    {
        if (!Compiled()) return false;
        _lua.DoString("__stFwSumFind('" + Escape(text) + "')");
        return true;
    }

    /// <summary>Starts a look fetch into fresh keyed globals; the key (≥ 1), or 0 when it could not start.</summary>
    public long Fetch(long charId)
    {
        if (charId <= 0 || charId >= MaxExactLuaInt || !Compiled()) return 0;
        var n = ++_serial;
        _lua.DoString("__stFwSumFetch(" + charId.ToString(CultureInfo.InvariantCulture) + ",'" + SummonLua.FetchResult(n) + "','" +
                      SummonLua.FetchModel(n) + "','" + SummonLua.FetchPortrait(n) + "')");
        return n;
    }

    /// <summary>Starts the custom-photo download for match <paramref name="index"/> of the last search into
    /// <paramref name="key"/>.</summary>
    public void Portrait(int index, string key)
    {
        if (Compiled()) _lua.DoString("__stFwSumAvGet(" + index.ToString(CultureInfo.InvariantCulture) + ",'" + key + "')");
    }

    /// <summary>The parked answer in <paramref name="global"/> (then cleared), or null while it is not there.</summary>
    public string? Take(string global)
    {
        var got = _lua.ReadGlobalString(global);
        if (string.IsNullOrEmpty(got)) return null;
        _lua.DoString("rawset(_G,'" + global + "',nil)");
        return got;
    }

    /// <summary>The parked model of fetch <paramref name="n"/> as its interop object (the global is cleared: the caller
    /// owns it now); null when nothing usable is parked.</summary>
    public object? TakeModel(long n)
    {
        var global = SummonLua.FetchModel(n);
        object? model = null;
        try { model = GlobalObject(global); }
        finally { _lua.DoString("rawset(_G,'" + global + "',nil)"); }
        return model;
    }

    /// <summary>A fetch whose summon was released before it answered: whatever it parked is recycled in Lua.</summary>
    public void Drop(long n)
    {
        if (Compiled()) _lua.DoString("__stFwSumDrop('" + SummonLua.FetchModel(n) + "')");
    }

    private bool Compiled()
    {
        if (!_lua.Ready) return false;
        if (_lua.TryReadGlobalBool(SummonLua.Flag, out var have) && have) return true;
        _lua.DoString(SummonLua.Chunk);
        return _lua.TryReadGlobalBool(SummonLua.Flag, out have) && have;
    }

    // The state is read per call (a Lua reset makes a new mainState); the method is bound once. Cold.
    private object? GlobalObject(string key)
    {
        _stateType ??= _types.FindType("LuaInterface.LuaState");
        if (_stateType is null) return null;
        var state = StellarInterop.FindPropertyUp(_stateType, "mainState")?.GetGetMethod(nonPublic: true)?.Invoke(null, null)
                    ?? StellarInterop.FindFieldUp(_stateType, "mainState")?.GetValue(null);
        if (state is null) return null;
        if (_getItem is null)
            foreach (var m in _stateType.GetMethods(BindingFlags.Public | BindingFlags.Instance))
                if (m.Name == "get_Item" && !m.IsGenericMethod && m.GetParameters() is { Length: 1 } ps && ps[0].ParameterType == typeof(string))
                {
                    _getItem = m;
                    break;
                }
        return _getItem?.Invoke(state, new object[] { key });
    }

    // Lua single-quoted string body: backslash / quote escaped, control chars as \ddd.
    internal static string Escape(string s)
    {
        var sb = new StringBuilder(s.Length + 8);
        foreach (var c in s)
        {
            if (c is '\\' or '\'') sb.Append('\\').Append(c);
            else if (c < 0x20) sb.Append('\\').Append(((int)c).ToString("000", CultureInfo.InvariantCulture));
            else sb.Append(c);
        }
        return sb.ToString();
    }
}
