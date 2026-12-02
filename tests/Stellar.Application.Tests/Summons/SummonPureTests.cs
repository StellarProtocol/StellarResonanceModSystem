using System;
using Stellar.Abstractions.Domain;
using Stellar.Application.Abstractions;
using Stellar.Application.Services;
using Stellar.Infrastructure.Game.Summons;
using Xunit;

namespace Stellar.Application.Tests.Summons;

// The pure halves of ISummons: the HideReal refcount, the forced person hides, and the Lua answer parsing.
public sealed class SummonPureTests
{
    [Fact]
    public void Hide_counts_flip_only_on_the_first_and_the_last()
    {
        var h = new SummonHideCounts();
        Assert.True(h.Add(7));
        Assert.False(h.Add(7));
        Assert.Equal(2, h.CountOf(7));
        Assert.False(h.Remove(7));
        Assert.Single(h.Uuids);
        Assert.True(h.Remove(7));
        Assert.Empty(h.Uuids);
        Assert.False(h.Remove(7));   // never below zero
        Assert.Equal((7L << 16) | 640, SummonHideCounts.PlayerUuid(7));
        Assert.True(new EntityId(SummonHideCounts.PlayerUuid(7)).IsPlayer);
    }

    [Fact]
    public void Forced_hides_apply_in_both_modes_even_to_kept_people()
    {
        const long A = 1, B = 2, F = 3;
        var listed = new PersonHideRequest(new[] { A }, null, new[] { F });
        Assert.True(listed.Hides(A));
        Assert.True(listed.Hides(F));
        Assert.False(listed.Hides(B));
        Assert.Contains(F, listed.Listed);   // the hide-list pass reaches them
        var showOnly = new PersonHideRequest(Array.Empty<long>(), new[] { B, F }, new[] { F });
        Assert.True(showOnly.Hides(F));      // kept, but a summon hides the real player
        Assert.False(showOnly.Hides(B));
        Assert.True(new PersonHideRequest(Array.Empty<long>(), null, new[] { F }).Active);
        Assert.False(new PersonHideRequest(Array.Empty<long>(), null, Array.Empty<long>()).Active);
    }

    [Fact]
    public void A_search_answer_parses_matches_cooldown_and_portraits()
    {
        var line = string.Join("\t", "1", "Qeno", "60123456", "8765", "2", "Stormblade", "60", "0", "http://x", "3", "101",
            "ui/p.png", "0", "1");
        var a = SummonAnswers.ParseFind("OK 1 10.0\n" + line);
        Assert.Equal(Stellar.Abstractions.Domain.SummonSearchState.Found, a.State);
        Assert.Equal(10f, a.Cooldown);
        var m = Assert.Single(a.Matches);
        Assert.Equal(new SummonMatch(60123456, 8765, "Qeno", 2, "Stormblade", 60), m);
        var p = Assert.Single(a.Portraits);
        Assert.Equal(new SummonPortraitPick(1, "ui/p.png", 0, true), p);
    }

    [Fact]
    public void Search_answers_for_none_cooldown_and_errors()
    {
        Assert.Equal(Stellar.Abstractions.Domain.SummonSearchState.NoneFound, SummonAnswers.ParseFind("OK 0 10.0").State);
        var cd = SummonAnswers.ParseFind("CD 4.5");
        Assert.Equal(Stellar.Abstractions.Domain.SummonSearchState.Cooldown, cd.State);
        Assert.Equal(4.5f, cd.Cooldown);
        Assert.Equal(Stellar.Abstractions.Domain.SummonSearchState.Failed, SummonAnswers.ParseFind("ERR errCode=5").State);
    }

    [Fact]
    public void A_missing_class_name_and_show_id_fall_back()
    {
        var line = string.Join("\t", "1", "nil", "42", "nil", "7", "", "1", "-1", "", "", "0", "nil", "0", "0");
        var m = Assert.Single(SummonAnswers.ParseFind("OK 1 10.0\n" + line).Matches);
        Assert.Equal("?", m.Name);
        Assert.Equal(42, m.ShowId);
        Assert.Equal("Class 7", m.ClassName);
    }

    [Fact]
    public void A_fetch_answer_parses_gender_and_name()
    {
        var ok = SummonAnswers.ParseFetch("OK\t2\tQeno");
        Assert.True(ok.Ok);
        Assert.Equal(2, ok.Gender);
        Assert.Equal("Qeno", ok.Name);
        Assert.Equal(1, SummonAnswers.ParseFetch("OK\t1\tBabel").Gender);
        var err = SummonAnswers.ParseFetch("ERR no social data for 42");
        Assert.False(err.Ok);
        Assert.Equal("ERR no social data for 42", err.Error);
        Assert.Null(ok.Portrait);   // the 3-field answer (no portrait pick)
    }

    [Fact]
    public void A_fetch_answer_carries_the_portrait_pick()
    {
        var a = SummonAnswers.ParseFetch("OK\t2\tQeno\tui/head/1\t0\t0");
        Assert.Equal("Qeno", a.Name);
        Assert.Equal("ui/head/1", a.Portrait!.ImagePath);
        Assert.Equal(0, a.Portrait.TextureId);
        Assert.False(a.Portrait.Custom);
        var b = SummonAnswers.ParseFetch("OK\t1\tBabel\tnil\t17\t1");
        Assert.Equal("", b.Portrait!.ImagePath);
        Assert.Equal(17, b.Portrait.TextureId);
        Assert.True(b.Portrait.Custom);
    }

    [Theory]
    [InlineData(typeof(Stellar.Abstractions.Services.ISummons), 8)]
    [InlineData(typeof(Stellar.Abstractions.Services.ISummonSearch), 6)]
    [InlineData(typeof(Stellar.Abstractions.Services.ISummonedInfo), 5)]
    [InlineData(typeof(Stellar.Abstractions.Services.ISummoned), 6)]
    public void Contract_member_counts_are_pinned(Type contract, int expected)
    {
        Assert.Equal(expected, ContractMembers.Count(contract));
        Assert.True(ContractMembers.Count(contract) <= 8, $"{contract.Name} exceeds the 8-member budget");
    }

    [Fact]
    public void Lua_text_is_escaped_for_a_single_quoted_literal()
    {
        Assert.Equal("it\\'s \\\\ \\010", SummonLuaBridge.Escape("it's \\ \n"));
    }
}
