using System;
using System.Collections.Generic;
using System.Diagnostics;
using Stellar.Abstractions.Diagnostics;
using Stellar.Abstractions.Domain.Inventory;
using Stellar.Abstractions.Services;

namespace Stellar.Infrastructure.Game;

/// <summary>
/// LIVE module inventory from the game's own Lua container mirror
/// (<c>Z.ContainerMgr.CharSerialize.itemPackage.packages[5].items</c>).
///
/// <para><b>Why it exists.</b> With the capture hook active the pull reader walks the C#
/// <c>CharSerialize</c> captured from the LOGIN full sync (WorldNtf method 21). Mid-session changes
/// (a new module, a level-up) arrive as method-22 dirty deltas that the GAME merges into its Lua
/// mirror; the framework only parses those for <c>mod.modSlots</c>. So the captured module list went
/// stale until relog. The Lua mirror is what the game's own module UI reads, so it is always current.</para>
///
/// <para><b>Cost shape</b> (Plugin-Performance-Rules §4, §7):</para>
/// <list type="bullet">
///   <item>Network thread: only flips a flag in <see cref="InventoryProbeState"/> when a delta touches
///         <c>itemPackage</c> (field 7) — O(1), no game/Lua access.</item>
///   <item>Main thread, ≤ 1 Hz, only inside a signal's short tail (<see cref="LiveModuleGate"/>): one
///         tiny compiled call that keeps a pure-Lua watcher registered on the CURRENT package-5 object
///         and returns the revision counter that watcher bumps. No Lua→C# callback (that crash class is
///         why the watcher only bumps a Lua number we poll).</item>
///   <item>Full walk only when that revision moved: a compile-once <c>_G</c> function builds ONE string,
///         C# reads it back once and parses it with a single forward scan.</item>
/// </list>
///
/// <para><b>Never blank.</b> Any Lua failure, a missing package, or a bridge that is not ready keeps the
/// previous state: <see cref="Current"/> stays what it was (null ⇒ the façade serves the captured
/// read). A full sync drops the live list so the fresh capture serves until the next walk.</para>
/// </summary>
internal sealed class PandaLiveModuleReader
{
    // ── Lua globals (all rawset/rawget — never trip a __newindex/__index on _G) ──
    internal const string RevFnGlobal = "__StellarModRevFn";
    internal const string RevOutGlobal = "__StellarModRevOut";
    internal const string WalkFnGlobal = "__StellarModWalk";
    internal const string BlobGlobal = "__StellarModBlob";

    // Defines the revision function ONCE. It (re)registers a pure-Lua watcher whenever packages[5] is a
    // different object than the one we registered on (a full sync / relog rebuilds the package objects,
    // dropping their watchers; package 5 may not exist until the first module is owned), bumping the
    // revision on registration so the caller walks the new object. The watcher is ONE shared _G function,
    // so the game's RegWatcher de-dupe (table.zcontains) also blocks double registration.
    // Out: −2 = no module package, −1 = mirror unreadable, ≥ 0 = revision. The rawset of the out value
    // is OUTSIDE the pcall so it is always written. `local wt=pk.Watcher wt:RegWatcher(w)` — never start a
    // statement with "(" in a one-line chunk (Lua 5.2+ parses it as a call on the previous expression).
    internal const string RevDefineChunk =
        "rawset(_G,\"" + RevFnGlobal + "\",function()" +
        " local r=-1" +
        " pcall(function()" +
        "  local pk=(((Z.ContainerMgr).CharSerialize).itemPackage).packages[5]" +
        "  if pk==nil then r=-2 return end" +
        "  if rawget(_G,\"__StellarModPkg\")~=pk then" +
        "   local w=rawget(_G,\"__StellarModWatch\")" +
        "   if w==nil then" +
        "    w=function() rawset(_G,\"__StellarModRev\",(rawget(_G,\"__StellarModRev\") or 0)+1) end" +
        "    rawset(_G,\"__StellarModWatch\",w)" +
        "   end" +
        "   local wt=pk.Watcher wt:RegWatcher(w)" +
        "   rawset(_G,\"__StellarModPkg\",pk)" +
        "   rawset(_G,\"__StellarModRev\",(rawget(_G,\"__StellarModRev\") or 0)+1)" +
        "  end" +
        "  r=rawget(_G,\"__StellarModRev\") or 0" +
        " end)" +
        " rawset(_G,\"" + RevOutGlobal + "\",r)" +
        " end)";

    // The per-poll one-liner. Clears the out value when the function is missing (Lua state rebuilt),
    // which is the C# side's cue to re-define it.
    internal const string RevCallChunk =
        "local f=rawget(_G,\"" + RevFnGlobal + "\") if f then f() else rawset(_G,\"" + RevOutGlobal + "\",nil) end";

    // Defines the full walk ONCE. Maps are zcontainer read-only wrappers whose __pairs yields nil values
    // (PandaLoadoutProbe.LiveState.cs "ZCONTAINER-SAFE MAP WALKS"), so items are walked key-only and
    // indexed (`for k in pairs(m) do local v=m[k]`). modParts is a plain 1-based array; levels is a map
    // read by direct index. Parts are emitted in modParts order with levels[attrId] (0 when absent) —
    // the captured reader's exact pairing. Header line: OK / NOPKG / ERR\t<msg>.
    internal const string WalkDefineChunk =
        "rawset(_G,\"" + WalkFnGlobal + "\",function()" +
        " local out={\"" + LiveModuleBlob.OkHeader + "\"} local n=1" +
        " local ok,err=pcall(function()" +
        "  local pk=(((Z.ContainerMgr).CharSerialize).itemPackage).packages[5]" +
        "  if pk==nil then out={\"" + LiveModuleBlob.NoPackageHeader + "\"} n=1 return end" +
        "  local items=pk.items" +
        "  for k in pairs(items) do" +
        "   local it=items[k]" +
        "   if it~=nil then" +
        "    local na=it.modNewAttr" +
        "    local mp=na and na.modParts" +
        "    if mp~=nil and #mp>0 then" +
        "     local pl=it.modPartLevel" +
        "     local lv=pl and pl.levels" +
        "     local s=tostring(it.uuid)..\",\"..tostring(it.configId)..\",\"..tostring(it.quality or 0)" +
        "     for i=1,#mp do" +
        "      local a=mp[i] local v=0" +
        "      if lv~=nil then v=lv[a] or 0 end" +
        "      s=s..\",\"..tostring(a)..\":\"..tostring(v)" +
        "     end" +
        "     n=n+1 out[n]=s" +
        "    end" +
        "   end" +
        "  end" +
        " end)" +
        " if ok then rawset(_G,\"" + BlobGlobal + "\",table.concat(out,\"\\n\",1,n))" +
        " else rawset(_G,\"" + BlobGlobal + "\",\"" + LiveModuleBlob.ErrorPrefix + "\\t\"..tostring(err)) end" +
        " end)";

    internal const string WalkCallChunk =
        "local f=rawget(_G,\"" + WalkFnGlobal + "\") if f then f() else rawset(_G,\"" + BlobGlobal + "\",nil) end";

    private readonly ILua _lua;
    private readonly IPluginLog _log;
    private readonly InventoryProbeState _state;
    private readonly Func<int, ModuleCategory> _categoryOf;
    private readonly LiveModuleGate _gate = new();

    private List<ModuleInfo>? _current;
    // Raw-blob memo: a byte-identical walk (the watcher fired for a field we don't serve) does no parse.
    private string? _lastRaw;
    private bool _firstWalkLogged;
    private bool _failureLogged;

    public PandaLiveModuleReader(ILua lua, IPluginLog log, InventoryProbeState state, Func<int, ModuleCategory> categoryOf)
    {
        _lua = lua;
        _log = log;
        _state = state;
        _categoryOf = categoryOf;
    }

    /// <summary>The live module list, or null when no successful walk is current (the façade then
    /// serves the captured read). Main thread only.</summary>
    internal IReadOnlyList<ModuleInfo>? Current => _current;

    /// <summary>
    /// Main-thread poll, called from the 1 Hz module read. Returns true when the list it SERVES
    /// changed (new walk result, or dropped by a full sync) — the caller bumps the inventory
    /// generation so the cached snapshot is rebuilt. Never throws.
    /// </summary>
    internal bool Poll()
    {
        var changed = false;
        try
        {
            // A full sync rebuilt the game's containers: anything walked before it belongs to the previous
            // sync (or character). Drop it so the fresh capture serves until the next walk.
            if (_state.ConsumeModuleFullSync())
            {
                _gate.Invalidate();
                _lastRaw = null;
                if (_current is not null) { _current = null; changed = true; }
            }

            // Not ready ⇒ leave the signal armed; the next poll retries.
            if (!_lua.Ready) return changed;
            if (!_gate.ShouldCheckRev(_state.ConsumeModuleItemsDirty())) return changed;

            var rev = ReadRevision();
            if (!_gate.ShouldWalk(rev)) return changed;

            return Walk(rev) || changed;
        }
        catch (Exception ex)
        {
            LogFailureOnce($"poll threw {ex.GetType().Name}: {ex.Message}");
            return changed;
        }
    }

    private double ReadRevision()
    {
        _lua.DoString(RevCallChunk);
        if (_lua.TryReadGlobalNumber(RevOutGlobal, out var rev)) return rev;

        // Function missing (first use, or the Lua state was rebuilt): define once, call again.
        _lua.DoString(RevDefineChunk);
        _lua.DoString(RevCallChunk);
        return _lua.TryReadGlobalNumber(RevOutGlobal, out rev) ? rev : -1;
    }

    // Runs the walk, parses it, and swaps the served list when it really changed. A failed walk keeps
    // the previous state and does NOT record the revision, so the next check in the tail retries.
    private bool Walk(double rev)
    {
        var t0 = Stopwatch.GetTimestamp();
        var raw = RunWalkChunk();
        var t1 = Stopwatch.GetTimestamp();

        if (raw is not null && raw == _lastRaw)
        {
            _gate.OnWalked(rev);
            LogWalk(_current?.Count ?? 0, t0, t1, t1, "unchanged");
            return false;
        }

        var status = LiveModuleBlob.Parse(raw, _categoryOf, out var modules, out var skipped);
        var t2 = Stopwatch.GetTimestamp();

        if (status != LiveModuleBlobStatus.Ok || modules is null)
        {
            // NoPackage here = the package vanished between the revision read and the walk (a full sync
            // racing us) — not an empty bag. Keep what we serve; the next check retries.
            if (status != LiveModuleBlobStatus.NoPackage)
                LogFailureOnce($"walk returned {status}: {Truncate(raw)}");
            return false;
        }

        _gate.OnWalked(rev);
        _lastRaw = raw;
        if (skipped > 0 && StellarDiagnostics.IsEnabled)
            _log.Info($"[Stellar][Inventory] live module walk skipped {skipped} malformed row(s)");

        var changed = !LiveModuleBlob.SameModules(_current, modules);
        if (changed) _current = modules;
        LogWalk(modules.Count, t0, t1, t2, changed ? "changed" : "same");

        if (!_firstWalkLogged)
        {
            _firstWalkLogged = true;
            _log.Info($"[Stellar][Inventory] live module read active: {modules.Count} modules");
        }
        return changed;
    }

    private string? RunWalkChunk()
    {
        _lua.DoString(WalkCallChunk);
        var raw = _lua.ReadGlobalString(BlobGlobal);
        if (raw is not null) return raw;

        _lua.DoString(WalkDefineChunk);
        _lua.DoString(WalkCallChunk);
        return _lua.ReadGlobalString(BlobGlobal);
    }

    private void LogWalk(int count, long t0, long t1, long t2, string outcome)
    {
        if (!StellarDiagnostics.IsEnabled) return;
        var lua = (t1 - t0) * 1000.0 / Stopwatch.Frequency;
        var parse = (t2 - t1) * 1000.0 / Stopwatch.Frequency;
        _log.Info($"[Stellar][Inventory] live module walk: {count} modules, {lua + parse:F2} ms " +
                  $"(lua {lua:F2} ms, parse {parse:F2} ms, {outcome})");
    }

    private void LogFailureOnce(string detail)
    {
        if (_failureLogged) return;
        _failureLogged = true;
        _log.Warning($"[Stellar][Inventory] live module read failed ({detail}); serving the login snapshot");
    }

    private static string Truncate(string? s)
        => s is null ? "(null)" : s.Length <= 160 ? s : s.Substring(0, 160) + "…";
}
