using System.Collections.Generic;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using Stellar.Application.Hosting;
using Stellar.Application.Services;
using Xunit;

namespace Stellar.Application.Tests.FreeCamera;

// 2.36.0 IEmotes.All: the row rules (KB Emote-Action-Catalog.md) and the refresh / change event around them.
public sealed class EmoteCatalogTests
{
    private sealed class FakeLua : ILua
    {
        public bool Ready { get; set; } = true;
        public readonly List<string> Chunks = new();
        public string? Catalog;
        public string? Wheel = "ok ";
        public void DoString(string chunk) => Chunks.Add(chunk);
        public bool TryReadGlobalBool(string key, out bool value) { value = false; return false; }
        public string? ReadGlobalString(string key) =>
            key != EmoteService.OutGlobal ? null : Chunks[^1].Contains("EmoteTableMgr") ? Catalog : Wheel;
        public bool TryReadGlobalNumber(string key, out double value) { value = 0; return false; }
    }

    [Theory]
    [InlineData(9001, 1, 1, "", true, EmoteKind.Player)]     // one-shot
    [InlineData(9214, 1, 2, "", true, EmoteKind.Player)]     // loop / held pose, range end
    [InlineData(10001, 1, 2, "", true, EmoteKind.Npc)]       // photo-partner body action
    [InlineData(10083, 1, 1, "1", true, EmoteKind.Npc)]
    public void Body_poses_are_kept(int id, int type, int emoteType, string isShow, bool hasAction, EmoteKind kind) =>
        Assert.Equal(kind, EmoteCatalog.Classify(id, type, emoteType, isShow, hasAction));

    [Theory]
    [InlineData(9001, 1, 1, "0", true)]      // hidden (IsShow "0")
    [InlineData(9001, 1, 1, "", false)]      // no action-table row = no animation
    [InlineData(9111, 1, 5, "", true)]       // prop action (needs an accessory)
    [InlineData(9001, 1, 6, "", true)]       // combination action
    [InlineData(9900, 3, 3, "", true)]       // two-person Hold Hands
    [InlineData(1001, 2, 4, "", true)]       // face expression
    [InlineData(9001, 2, 1, "", true)]       // not Type Action
    [InlineData(50, 1, 1, "", true)]         // pet
    [InlineData(9215, 1, 1, "", true)]       // outside both ranges
    [InlineData(10084, 1, 2, "", true)]
    public void Everything_else_is_left_out(int id, int type, int emoteType, string isShow, bool hasAction) =>
        Assert.Null(EmoteCatalog.Classify(id, type, emoteType, isShow, hasAction));

    private const string Rows =
        "10002\t1\t2\t\t1\tPartner pose\tui/npc\n" +
        "9011\t1\t1\t\t1\tWave\tui/wave\n" +
        "9005\t1\t2\t0\t1\tHidden\tui/h\n" +
        "9001\t1\t2\t\t1\tSit\tui/sit\n" +
        "bad line\n" +
        "9002\t1\t1\t\t1";

    [Fact]
    public void Parse_keeps_body_poses_players_first_each_in_id_order()
    {
        var list = EmoteCatalog.Parse(Rows);
        Assert.Equal(new[] { 9001, 9011, 10002 }, new[] { list[0].Id, list[1].Id, list[2].Id });
        Assert.Equal(3, list.Count);
        Assert.True(list[0].Looping);
        Assert.False(list[1].Looping);
        Assert.Equal("Wave", list[1].Name);
        Assert.Equal("ui/wave", list[1].IconPath);
        Assert.Equal(EmoteKind.Player, list[1].Kind);
        Assert.Equal(EmoteKind.Npc, list[2].Kind);
    }

    [Fact]
    public void The_chunk_reads_both_ranges_quietly_and_builds_no_packet()
    {
        var chunk = EmoteCatalog.Chunk;
        Assert.Contains("for id = 9001, 9214 do", chunk);
        Assert.Contains("for id = 10001, 10083 do", chunk);
        Assert.Contains("et.GetRow(id, true)", chunk);
        Assert.Contains("at.GetRow(id, true)", chunk);
        Assert.DoesNotContain("Send", chunk);
    }

    [Fact]
    public void Refresh_fills_All_and_raises_only_on_change()
    {
        var lua = new FakeLua { Catalog = "ok " + Rows };
        var s = new EmoteService(lua, _ => { });
        var raised = 0;
        s.AllChanged += () => raised++;
        s.Refresh();
        s.Refresh();
        Assert.Equal(1, raised);
        Assert.Equal(3, s.All.Count);
        Assert.Empty(s.Unlocked);
    }

    [Fact]
    public void A_catalog_error_keeps_the_previous_list_warns_and_still_reads_the_wheel()
    {
        var lua = new FakeLua { Catalog = "ok " + Rows, Wheel = "ok 9011\tWave\ticon\t0" };
        var warn = new List<string>();
        var s = new EmoteService(lua, warn.Add);
        s.Refresh();
        lua.Catalog = "err attempt to index a nil value";
        s.Refresh();
        Assert.Equal(3, s.All.Count);
        Assert.Single(s.Unlocked);
        Assert.Single(warn);
    }

    [Fact]
    public void All_is_empty_until_lua_is_ready()
    {
        var lua = new FakeLua { Ready = false, Catalog = "ok " + Rows };
        var s = new EmoteService(lua, _ => { });
        s.Refresh();
        Assert.Empty(s.All);
        Assert.Empty(lua.Chunks);
    }

    [Fact]
    public void Kind_defaults_to_player_and_the_positional_constructor_is_unchanged()
    {
        Assert.Equal(EmoteKind.Player, new EmoteInfo(9001, "Sit", "", true).Kind);
        Assert.NotNull(typeof(EmoteInfo).GetConstructor(new[] { typeof(int), typeof(string), typeof(string), typeof(bool) }));
    }

    [Fact]
    public void Facade_release_drops_its_all_handlers()
    {
        var lua = new FakeLua { Catalog = "ok " + Rows };
        var s = new EmoteService(lua, _ => { });
        var p = new PluginEmotes(s);
        var calls = 0;
        p.AllChanged += () => calls++;
        p.ReleaseAll();
        s.Refresh();
        Assert.Equal(0, calls);
    }
}
