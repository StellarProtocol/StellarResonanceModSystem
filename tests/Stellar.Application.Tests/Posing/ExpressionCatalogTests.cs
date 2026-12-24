using System;
using System.Linq;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using Stellar.Application.Hosting;
using Stellar.Application.Services;
using Xunit;

namespace Stellar.Application.Tests.Posing;

// 2.42.0 IPosing.AllExpressions: the row rules (KB Emote-Action-Catalog.md), the lazy read behind the same retry latch as
// Expressions, and that a pose target takes any id of the table — unlocked or not.
public sealed class ExpressionCatalogTests
{
    [Theory]
    [InlineData(1001, "", 301, 401, EmoteKind.Player)]
    [InlineData(1025, "1", 325, 425, EmoteKind.Player)]   // range end
    [InlineData(2001, "", 16, 16, EmoteKind.Npc)]
    [InlineData(2148, "", 163, 163, EmoteKind.Npc)]
    [InlineData(1002, "", 0, 402, EmoteKind.Player)]      // a face for one gender is enough
    [InlineData(1002, "", 302, 0, EmoteKind.Player)]
    public void Faces_are_kept(int id, string isShow, int male, int female, EmoteKind kind) =>
        Assert.Equal(kind, ExpressionCatalog.Classify(id, 2, isShow, male, female));

    [Theory]
    [InlineData(2020, 2, "0", 35, 35)]     // hidden (IsShow "0")
    [InlineData(1001, 1, "", 301, 401)]    // a body action, not a face
    [InlineData(1001, 3, "", 301, 401)]    // two-person
    [InlineData(1001, 2, "", 0, 0)]        // no face data
    [InlineData(1000, 2, "", 1, 1)]        // outside both ranges
    [InlineData(1026, 2, "", 1, 1)]
    [InlineData(2000, 2, "", 1, 1)]
    [InlineData(2149, 2, "", 1, 1)]
    public void Everything_else_is_left_out(int id, int type, string isShow, int male, int female) =>
        Assert.Null(ExpressionCatalog.Classify(id, type, isShow, male, female));

    private const string Rows =
        "2013\t2\t\t28\t28\tAirona - Shy\n" +
        "1015\t2\t\t315\t0\tStartled\n" +
        "2002\t2\t0\t17\t17\tHidden\n" +
        "1003\t2\t\t303\t403\tAngry\n" +
        "1004\t2\t\t0\t404\tUpset\n" +
        "2001\t2\t\t16\t16\tAirona - Normal\n" +
        "1005\t2\t\t0\t0\tNo face\n" +
        "1006\t1\t\t306\t406\tNot a face\n" +
        "bad line\n" +
        "1007\t2\t\t307\t407";

    [Fact]
    public void Parse_keeps_faces_players_first_each_in_id_order()
    {
        var list = ExpressionCatalog.Parse(Rows);
        Assert.Equal(new[] { 1003, 1004, 1015, 2001, 2013 }, list.Select(e => e.Id));
        Assert.Equal(new[] { EmoteKind.Player, EmoteKind.Player, EmoteKind.Player, EmoteKind.Npc, EmoteKind.Npc }, list.Select(e => e.Kind));
        Assert.Equal(("Angry", 303, 403), (list[0].Name, list[0].MaleFaceId, list[0].FemaleFaceId));
        Assert.Equal((404, 404), (list[1].MaleFaceId, list[1].FemaleFaceId));   // one missing gender falls back to the other
        Assert.Equal((315, 315), (list[2].MaleFaceId, list[2].FemaleFaceId));
        Assert.Equal((28, 28), (list[4].MaleFaceId, list[4].FemaleFaceId));
    }

    [Fact]
    public void An_error_or_no_answer_is_an_empty_list()
    {
        Assert.Equal(5, PosingLua.ParseAllExpressions("ok " + Rows).Count);
        Assert.Empty(PosingLua.ParseAllExpressions("ok "));
        Assert.Empty(PosingLua.ParseAllExpressions("err attempt to index a nil value"));
        Assert.Empty(PosingLua.ParseAllExpressions(null));
    }

    [Fact]
    public void The_chunk_reads_both_ranges_quietly_from_the_emote_table_only()
    {
        var chunk = ExpressionCatalog.Chunk;
        Assert.Contains("for id = 1001, 1025 do", chunk);
        Assert.Contains("for id = 2001, 2148 do", chunk);
        Assert.Contains("et.GetRow(id, true)", chunk);
        Assert.Contains("FaceDataId", chunk);
        Assert.DoesNotContain("FacialLibrary", chunk);   // an overlapping but different id space
        Assert.DoesNotContain("Send", chunk);
    }

    [Fact]
    public void Kind_defaults_to_player_and_the_positional_constructor_is_unchanged()
    {
        Assert.Equal(EmoteKind.Player, new ExpressionInfo(1001, "Neutral", 301, 401).Kind);
        Assert.NotNull(typeof(ExpressionInfo).GetConstructor(new[] { typeof(int), typeof(string), typeof(int), typeof(int) }));
    }

    [Fact]
    public void All_expressions_are_read_once_and_leave_the_unlocked_list_alone()
    {
        var r = new PosingRig();
        IPosing plugin = new PluginPosing(r.Svc, new object());
        Assert.Equal(4, r.Svc.AllExpressions.Count);
        Assert.Equal(4, plugin.AllExpressions.Count);
        Assert.Equal(1, r.Backend.AllExpressionReads);
        Assert.Equal(0, r.Backend.ExpressionReads);
        Assert.Equal(new[] { 1003, 1015 }, plugin.Expressions.Select(e => e.Id));
        Assert.Equal(1, r.Backend.AllExpressionReads);
    }

    [Fact]
    public void A_target_takes_locked_and_npc_faces_and_ignores_unknown_ids()
    {
        var r = new PosingRig();
        var t = r.Target(2);
        t.SetExpression(1003, hold: true);
        Assert.Equal(0, r.Backend.AllExpressionReads);   // an unlocked face never needs the table
        t.SetExpression(1025, hold: true);
        t.SetExpression(2013, hold: false);
        t.SetExpression(2002, hold: true);               // hidden: not in the list
        Assert.Equal(new[] { "face 1003 hold=True", "face 1025 hold=True", "face 2013 hold=False" }, r.Backend.Model(2).Calls);
        Assert.Equal(28, r.Svc.FindExpression(2013)!.FemaleFaceId);
        Assert.Equal(EmoteKind.Npc, r.Svc.FindExpression(2013)!.Kind);
        Assert.Null(r.Svc.FindExpression(2002));
    }

    [Fact]
    public void An_npc_face_works_while_nothing_is_unlocked()
    {
        var r = new PosingRig();
        r.Backend.ExpressionList = new();
        r.Target(1).SetExpression(2013, hold: true);
        Assert.Equal(new[] { "face 2013 hold=True" }, r.Backend.Model(1).Calls);
    }

    [Fact]
    public void An_empty_table_retries_at_most_every_5_seconds()
    {
        var r = new PosingRig();
        var full = r.Backend.AllExpressionList;
        r.Backend.AllExpressionList = new();
        Assert.Empty(r.Svc.AllExpressions);
        r.Backend.AllExpressionList = full;
        Assert.Empty(r.Svc.AllExpressions);
        Assert.Equal(1, r.Backend.AllExpressionReads);
        Assert.Equal(2, r.Svc.Expressions.Count);        // each list has its own latch
        r.NowMs += 5_000;
        Assert.Equal(4, r.Svc.AllExpressions.Count);
        Assert.Equal(4, r.Svc.AllExpressions.Count);
        Assert.Equal(2, r.Backend.AllExpressionReads);
    }

    [Fact]
    public void A_throwing_table_read_warns_once_per_retry_window()
    {
        var r = new PosingRig();
        r.Backend.ThrowOnReadAllExpressions = true;
        Assert.Empty(r.Svc.AllExpressions);
        Assert.Empty(r.Svc.AllExpressions);
        Assert.Equal(1, r.Backend.AllExpressionReads);
        Assert.Single(r.Warnings, w => w.Contains("expression table", StringComparison.Ordinal));
        r.NowMs += 5_000;
        r.Backend.ThrowOnReadAllExpressions = false;
        Assert.Equal(4, r.Svc.AllExpressions.Count);
    }
}
