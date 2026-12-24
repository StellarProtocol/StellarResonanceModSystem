using System;
using System.Globalization;
using System.Reflection;
using Stellar.Abstractions.Services;
using Stellar.Application.Abstractions;

namespace Stellar.Infrastructure.Game;

/// <summary>
/// <see cref="IRegionSignalReader"/> over the live game. Ported from AccountSwitcher's proven region reads
/// (<c>Plugin.Region.cs</c>, JP + SEA + Global validated live):
/// <list type="bullet">
/// <item><c>Panda.Core.GameContext.PublishChannel</c> — a static IL2CPP enum property (not exposed to Lua). The type and
/// getter are bound once; a type miss is retried (game types load lazily, <c>FindType</c> doesn't cache misses).</item>
/// <item>Lua <c>Z.SDKLogin.GetPlatform()</c> — static DOT-call, available at the login screen pre-login. Read
/// one-way: a pcall'd chunk <c>tostring</c>s the value into a scratch global, we read it back through the type-strict
/// <see cref="ILua.ReadGlobalString"/>, then clear it (no Lua→C# callback — those crash the game).</item>
/// </list>
/// Main-thread only; called at most once a second until detection is final, then never again. Never throws.
/// </summary>
internal sealed class PandaRegionSignalReader : IRegionSignalReader
{
    private const string PlatGlobal = "__stellar_region_plat";
    // Compiled per call by tolua's DoString, but only ~1 Hz for a few seconds per session — not worth a cached function.
    private const string ReadChunk =
        "rawset(_G,'" + PlatGlobal + "', nil)\n" +
        "local ok, v = pcall(function() return Z.SDKLogin.GetPlatform() end)\n" +
        "if ok and v ~= nil then rawset(_G,'" + PlatGlobal + "', tostring(v)) end\n";
    private const string ClearChunk = "rawset(_G,'" + PlatGlobal + "', nil)";

    private const BindingFlags StaticAny =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.FlattenHierarchy;

    private readonly ILua _lua;
    private PropertyInfo? _channelProp;
    private MethodInfo? _channelGetter;
    private bool _channelBound;

    public PandaRegionSignalReader(ILua lua) => _lua = lua;

    public bool LuaReady
    {
        get { try { return _lua.Ready; } catch { return false; } }
    }

    public int? ReadPublishChannel()
    {
        try
        {
            if (!_channelBound && !TryBindChannel()) return null;
            // IL2CPP interop exposes the static as a property (fields are properties too); fall back to the raw getter.
            var v = _channelProp != null ? _channelProp.GetValue(null) : _channelGetter!.Invoke(null, null);
            return v == null ? null : Convert.ToInt32(v, CultureInfo.InvariantCulture);   // boxed enum → int
        }
        catch { return null; }
    }

    private bool TryBindChannel()
    {
        var t = StellarInterop.FindType("Panda.Core.GameContext");
        if (t == null) return false;   // not loaded yet — retry next attempt
        _channelProp = t.GetProperty("PublishChannel", StaticAny);
        if (_channelProp == null) _channelGetter = t.GetMethod("get_PublishChannel", StaticAny, null, Type.EmptyTypes, null);
        _channelBound = _channelProp != null || _channelGetter != null;
        return _channelBound;
    }

    public int? ReadPlatform()
    {
        try
        {
            _lua.DoString(ReadChunk);
            var raw = _lua.ReadGlobalString(PlatGlobal);
            _lua.DoString(ClearChunk);
            return ParseIntOrNull(raw);
        }
        catch { return null; }
    }

    // Lua tostring of a number comes back "6" or "6.0" depending on the Lua build — accept both.
    internal static int? ParseIntOrNull(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return i;
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
            && d == Math.Floor(d) && d >= int.MinValue && d <= int.MaxValue) return (int)d;
        return null;
    }
}
