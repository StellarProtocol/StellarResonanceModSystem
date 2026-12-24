using System.Collections.Generic;
using Stellar.Abstractions.Domain.Inventory;
using Stellar.Abstractions.Services;
using Stellar.Infrastructure.Game;
using Xunit;

namespace Stellar.Application.Tests.Inventory;

/// <summary>
/// The live module reader's orchestration against a scripted <see cref="ILua"/>: the network-thread
/// signals gate the Lua calls, a moved revision walks, an unmoved one does not, and EVERY Lua failure
/// keeps the previous state — so the façade falls back to the captured read instead of serving an
/// empty list. The real Lua chunks are not executed here (no game); they are matched by identity.
/// </summary>
public sealed class PandaLiveModuleReaderTests
{
    /// <summary>Scripted Lua: models the two compile-once functions and the globals they write.</summary>
    private sealed class FakeLua : ILua
    {
        public bool Ready { get; set; } = true;
        public bool RevDefined, WalkDefined;
        public double? Rev = 1;            // null → the rev function leaves no number (unreadable)
        public string? Blob = "OK";
        public int RevCalls, WalkCalls;
        private readonly Dictionary<string, object?> _g = new();

        public void DoString(string chunk)
        {
            if (!Ready) return;
            if (chunk == PandaLiveModuleReader.RevDefineChunk) RevDefined = true;
            else if (chunk == PandaLiveModuleReader.WalkDefineChunk) WalkDefined = true;
            else if (chunk == PandaLiveModuleReader.RevCallChunk)
            {
                RevCalls++;
                _g[PandaLiveModuleReader.RevOutGlobal] = RevDefined ? Rev : null;
            }
            else if (chunk == PandaLiveModuleReader.WalkCallChunk)
            {
                WalkCalls++;
                _g[PandaLiveModuleReader.BlobGlobal] = WalkDefined ? Blob : null;
            }
        }

        public bool TryReadGlobalBool(string key, out bool value) { value = false; return false; }

        public string? ReadGlobalString(string key) => _g.TryGetValue(key, out var v) ? v as string : null;

        public bool TryReadGlobalNumber(string key, out double value)
        {
            if (_g.TryGetValue(key, out var v) && v is double d) { value = d; return true; }
            value = 0;
            return false;
        }
    }

    private static (PandaLiveModuleReader Reader, FakeLua Lua, InventoryProbeState State) Make()
    {
        var lua = new FakeLua();
        var state = new InventoryProbeState();
        var reader = new PandaLiveModuleReader(lua, new StubLog(), state, _ => ModuleCategory.Defend);
        return (reader, lua, state);
    }

    [Fact]
    public void FirstPoll_DefinesTheFunctions_AndServesTheWalk()
    {
        var (reader, lua, _) = Make();   // items-dirty starts armed
        lua.Blob = "OK\n1,5,4,1110:3";

        Assert.True(reader.Poll());
        Assert.True(lua.RevDefined);
        Assert.True(lua.WalkDefined);
        var m = Assert.Single(reader.Current!);
        Assert.Equal(1L, m.Uuid);
        Assert.Equal(ModuleCategory.Defend, m.Category);
    }

    [Fact]
    public void NoSignal_NoLuaCalls()
    {
        var (reader, lua, _) = Make();
        reader.Poll();
        for (var i = 0; i < LiveModuleGate.TailChecks; i++) reader.Poll();   // drain the startup tail
        var revCalls = lua.RevCalls;

        Assert.False(reader.Poll());
        Assert.Equal(revCalls, lua.RevCalls);
    }

    [Fact]
    public void ItemChurn_WithoutARevisionMove_ChecksButNeverWalks()
    {
        var (reader, lua, state) = Make();
        reader.Poll();
        var walks = lua.WalkCalls;

        state.SignalModuleItemsMaybeChanged();   // e.g. a potion was used — package 5 untouched
        Assert.False(reader.Poll());
        Assert.Equal(walks, lua.WalkCalls);
    }

    [Fact]
    public void NewModule_RevisionMoves_ServesTheNewList()
    {
        var (reader, lua, state) = Make();
        lua.Blob = "OK\n1,5,4,1110:3";
        reader.Poll();

        lua.Rev = 2;
        lua.Blob = "OK\n1,5,4,1110:3\n2,6,4,1111:1";
        state.SignalModuleItemsMaybeChanged();

        Assert.True(reader.Poll());
        Assert.Equal(2, reader.Current!.Count);
    }

    [Fact]
    public void MergeLandsAfterTheSignal_IsStillCaughtInsideTheTail()
    {
        var (reader, lua, state) = Make();
        reader.Poll();

        state.SignalModuleItemsMaybeChanged();
        Assert.False(reader.Poll());              // game has not merged yet: revision unchanged

        lua.Rev = 2;                              // …merged on a later frame
        lua.Blob = "OK\n7,5,4,1110:3";
        Assert.True(reader.Poll());               // next poll in the tail walks it
        Assert.Equal(7L, Assert.Single(reader.Current!).Uuid);
    }

    [Fact]
    public void LevelChange_SameUuid_IsAServedChange()
    {
        var (reader, lua, state) = Make();
        lua.Blob = "OK\n1,5,4,1110:3";
        reader.Poll();

        lua.Rev = 2;
        lua.Blob = "OK\n1,5,4,1110:4";
        state.SignalModuleItemsMaybeChanged();

        Assert.True(reader.Poll());
        Assert.Equal(4, reader.Current![0].Parts[0].Value);
    }

    [Theory]
    [InlineData("ERR\tboom")]
    [InlineData(null)]
    [InlineData("NOPKG")]
    public void LuaFailure_LeavesNoLiveList_SoTheCapturedReadServes(string? blob)
    {
        var (reader, lua, _) = Make();
        lua.Blob = blob;

        Assert.False(reader.Poll());
        Assert.Null(reader.Current);

        var captured = new ModuleSnapshot(new List<ModuleInfo>
        {
            new(42, 1, string.Empty, 4, ModuleCategory.Attack, new List<ModulePart> { new(1110, string.Empty, 5) }),
        }, 0);
        Assert.True(PandaInventoryProbe.ReadModulesPreferLive(reader.Current,
            (out ModuleSnapshot s) => { s = captured; return true; }, out var served));
        Assert.Same(captured, served);
    }

    [Fact]
    public void LuaFailureAfterAGoodWalk_KeepsTheGoodList()
    {
        var (reader, lua, state) = Make();
        lua.Blob = "OK\n1,5,4,1110:3";
        reader.Poll();

        lua.Rev = 2;
        lua.Blob = "ERR\tboom";
        state.SignalModuleItemsMaybeChanged();

        Assert.False(reader.Poll());
        Assert.Equal(1L, Assert.Single(reader.Current!).Uuid);
    }

    [Fact]
    public void UnreadableMirror_NeverWalks()
    {
        var (reader, lua, _) = Make();
        lua.Rev = -1;
        Assert.False(reader.Poll());
        Assert.Equal(0, lua.WalkCalls);
        Assert.Null(reader.Current);
    }

    [Fact]
    public void FullSync_DropsTheLiveList_ThenRewalks()
    {
        var (reader, lua, state) = Make();
        lua.Blob = "OK\n1,5,4,1110:3";
        reader.Poll();

        state.SignalModuleFullSync();
        lua.Ready = false;                        // Lua not usable this poll: the drop still happens
        Assert.True(reader.Poll());
        Assert.Null(reader.Current);

        lua.Ready = true;                         // same revision — the invalidation still forces a walk
        Assert.True(reader.Poll());
        Assert.NotNull(reader.Current);
    }

    [Fact]
    public void LiveList_IsPreferredOverTheCapturedRead()
    {
        var (reader, lua, _) = Make();
        lua.Blob = "OK\n1,5,4,1110:3";
        reader.Poll();

        var fallbackCalled = false;
        Assert.True(PandaInventoryProbe.ReadModulesPreferLive(reader.Current,
            (out ModuleSnapshot s) => { fallbackCalled = true; s = null!; return false; }, out var served));
        Assert.False(fallbackCalled);
        Assert.Same(reader.Current, served.Modules);
    }
}
