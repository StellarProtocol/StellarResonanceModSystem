using System.Linq;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using Stellar.Application.Abstractions;
using Stellar.Application.Hosting;
using Stellar.Application.Services;
using Xunit;

namespace Stellar.Application.Tests.Summons;

// ISummons (framework 2.38.0): per-call rules, the synthetic id range, the state machine and the lifetimes.
public sealed class SummonServiceTests
{
    private const long Qeno = 60123456;

    [Fact]
    public void Summon_ids_are_synthetic_distinct_and_never_players_or_monsters()
    {
        var r = new SummonRig();
        var a = r.Svc.Summon(new object(), Qeno, null)!;
        var b = r.Svc.Summon(new object(), Qeno, null)!;
        Assert.NotEqual(a.Id, b.Id);
        foreach (var id in new[] { a.Id, b.Id })
        {
            Assert.True(SummonIds.IsSummon(id));
            Assert.False(id.IsPlayer);
            Assert.False(id.IsMonster);
            Assert.False(id.IsNone);
        }
        Assert.False(SummonIds.IsSummon(new EntityId((Qeno << 16) | 640)));
        Assert.False(SummonIds.IsSummon(new EntityId(SummonIds.TypeMarker)));   // the marker alone is not the range
    }

    [Fact]
    public void Summon_ids_stay_in_range_past_the_serial_wrap()
    {
        var id = SummonIds.FromSerial((1L << 45) + 7);
        Assert.True(SummonIds.IsSummon(id));
        Assert.True(id.Value > 0);
        Assert.NotEqual(SummonIds.FromSerial(1), SummonIds.FromSerial(2));
    }

    [Fact]
    public void Loading_then_ready_raises_state_changes_and_exposes_the_model()
    {
        var r = new SummonRig();
        var s = r.Svc.Summon(new object(), Qeno, null)!;
        var states = 0;
        s.StateChanged += () => states++;
        Assert.Equal(SummonState.Loading, s.State);
        Assert.Null(s.Model);
        r.Land();
        Assert.Equal(SummonState.Ready, s.State);
        Assert.Same(r.Backend.Builds[0].TheModel, s.Model);
        Assert.Equal("Qeno", s.Name);
        Assert.Equal(1, states);
        Assert.True(r.Backend.Builds[0].Reasserts >= 1);   // visible from its first frame
    }

    [Fact]
    public void A_failed_build_leaves_the_registry_with_its_reason()
    {
        var r = new SummonRig();
        var owner = new object();
        var s = r.Svc.Summon(owner, Qeno, null)!;
        r.Backend.Builds[0].Next = SummonBuildStatus.Failed;
        r.Svc.Tick();
        Assert.Equal(SummonState.Failed, s.State);
        Assert.Equal("scripted", s.FailReason);
        Assert.Empty(r.Svc.ListFor(owner));
        Assert.Equal(0, r.Svc.LiveCount);
        Assert.Equal(1, r.Backend.Builds[0].Recycled);
    }

    [Fact]
    public void A_request_the_game_refuses_is_failed_at_once_and_not_listed()
    {
        var r = new SummonRig();
        r.Backend.Refuse = true;
        var owner = new object();
        var s = r.Svc.Summon(owner, Qeno, null)!;
        Assert.Equal(SummonState.Failed, s.State);
        Assert.Empty(r.Svc.ListFor(owner));
    }

    [Fact]
    public void Unique_reuses_the_plugins_own_live_summon_but_not_another_plugins()
    {
        var r = new SummonRig();
        var ps = new object();
        var ms = new object();
        var unique = new SummonOptions { Unique = true };
        var first = r.Svc.Summon(ps, Qeno, unique);
        Assert.Same(first, r.Svc.Summon(ps, Qeno, unique));
        Assert.NotSame(first, r.Svc.Summon(ms, Qeno, unique));   // Motion Studio's own copy
        Assert.NotSame(first, r.Svc.Summon(ps, Qeno, null));     // not Unique: a second one
        Assert.Equal(3, r.Svc.LiveCount);
    }

    [Fact]
    public void Unique_after_a_release_makes_a_new_one()
    {
        var r = new SummonRig();
        var ps = new object();
        var first = r.Svc.Summon(ps, Qeno, new SummonOptions { Unique = true })!;
        first.Release();
        var second = r.Svc.Summon(ps, Qeno, new SummonOptions { Unique = true });
        Assert.NotSame(first, second);
    }

    [Fact]
    public void HideReal_hides_the_real_player_from_ready_until_the_last_summon_ends()
    {
        var r = new SummonRig();
        var flips = 0;
        r.Svc.HiddenChanged += () => flips++;
        var hide = new SummonOptions { HideReal = true };
        var a = r.Svc.Summon(new object(), Qeno, hide)!;
        var b = r.Svc.Summon(new object(), Qeno, hide)!;
        Assert.Empty(r.Svc.HiddenUuids);   // not while loading
        r.Land();
        Assert.Equal(new[] { (Qeno << 16) | 640 }, r.Svc.HiddenUuids.ToArray());
        Assert.Equal(1, flips);
        a.Release();
        Assert.Single(r.Svc.HiddenUuids);   // b still hides them
        b.Release();
        Assert.Empty(r.Svc.HiddenUuids);
        Assert.Equal(2, flips);
    }

    [Fact]
    public void A_summon_without_HideReal_never_hides()
    {
        var r = new SummonRig();
        r.Svc.Summon(new object(), Qeno, null);
        r.Land();
        Assert.Empty(r.Svc.HiddenUuids);
    }

    [Fact]
    public void Release_tells_posing_first_then_recycles_and_is_idempotent()
    {
        var r = new SummonRig();
        var s = r.Svc.Summon(new object(), Qeno, null)!;
        r.Land();
        var recycledWhenPosingHeard = -1;
        r.Svc.Releasing += _ => recycledWhenPosingHeard = r.Backend.Builds[0].Recycled;
        s.Release();
        s.Release();
        Assert.Equal(0, recycledWhenPosingHeard);   // the model still lived when posing released its target
        Assert.Equal(new[] { s.Id.Value }, r.PosingReleased.ToArray());
        Assert.Equal(1, r.Backend.Builds[0].Recycled);
        Assert.Equal(SummonState.Released, s.State);
        Assert.Null(s.Model);
    }

    [Fact]
    public void Releasing_while_loading_recycles_and_a_late_landing_is_ignored()
    {
        var r = new SummonRig();
        var s = r.Svc.Summon(new object(), Qeno, null)!;
        s.Release();
        r.Land();
        Assert.Equal(SummonState.Released, s.State);
        Assert.Equal(1, r.Backend.Builds[0].Recycled);
    }

    [Fact]
    public void Scene_end_releases_scene_bound_summons_and_a_zone_change_releases_all()
    {
        var r = new SummonRig();
        var bound = r.Svc.Summon(new object(), Qeno, new SummonOptions { SceneBound = true })!;
        var free = r.Svc.Summon(new object(), Qeno, null)!;
        r.Land();
        r.Svc.SceneEnded(CameraReleaseReason.GamePhotoMode);   // 2026-12-17: the game's camera mode keeps the scene
        Assert.Equal(SummonState.Ready, bound.State);
        Assert.Equal(SummonState.Ready, free.State);
        r.Svc.SceneEnded(CameraReleaseReason.Cutscene);
        Assert.Equal(SummonState.Released, bound.State);
        Assert.Equal(SummonState.Ready, free.State);
        r.Svc.SceneEnded(CameraReleaseReason.SceneChanged);
        Assert.Equal(SummonState.Released, free.State);
    }

    [Fact]
    public void Logout_and_unload_release_every_summon()
    {
        var r = new SummonRig();
        var a = r.Svc.Summon(new object(), Qeno, null)!;
        r.Svc.SceneEnded(CameraReleaseReason.Disconnected);
        Assert.Equal(SummonState.Released, a.State);
        var b = r.Svc.Summon(new object(), Qeno, null)!;
        r.Svc.SceneEnded(CameraReleaseReason.PluginUnloaded);
        Assert.Equal(SummonState.Released, b.State);
    }

    [Fact]
    public void The_cap_counts_every_plugin()
    {
        var r = new SummonRig();
        for (var i = 0; i < SummonOptions.MaxSummons; i++) Assert.NotNull(r.Svc.Summon(new object(), Qeno + i, null));
        Assert.Null(r.Svc.Summon(new object(), Qeno, null));
        r.Svc.SceneEnded(CameraReleaseReason.SceneChanged);
        Assert.NotNull(r.Svc.Summon(new object(), Qeno, null));
    }

    [Fact]
    public void Nothing_is_made_while_unavailable_or_for_a_bad_id()
    {
        var r = new SummonRig();
        Assert.Null(r.Svc.Summon(new object(), 0, null));
        r.Available = false;
        Assert.Null(r.Svc.Summon(new object(), Qeno, null));
        r.Available = true;
        r.Backend.IsReady = false;
        Assert.Null(r.Svc.Summon(new object(), Qeno, null));
        Assert.Empty(r.Backend.Builds);
    }

    [Fact]
    public void The_plugin_facade_scopes_list_find_and_release_and_unload_drops_handlers()
    {
        var r = new SummonRig();
        var a = new PluginSummons(r.Svc, new object());
        var b = new PluginSummons(r.Svc, new object());
        var raised = 0;
        a.Changed += () => raised++;
        var mine = a.Summon(Qeno)!;
        var theirs = b.Summon(Qeno)!;
        Assert.Same(mine, Assert.Single(a.Summoned));
        Assert.Null(a.Find(theirs.Id));
        Assert.Same(mine, a.Find(mine.Id));
        a.Unload();
        Assert.Equal(SummonState.Released, mine.State);
        Assert.Equal(SummonState.Loading, theirs.State);
        var before = raised;
        theirs.Release();
        Assert.Equal(before, raised);
    }

    [Fact]
    public void The_list_view_is_the_same_instance_until_it_changes()
    {
        var r = new SummonRig();
        var owner = new object();
        r.Svc.Summon(owner, Qeno, null);
        var first = r.Svc.ListFor(owner);
        Assert.Same(first, r.Svc.ListFor(owner));
        r.Svc.Summon(owner, Qeno + 1, null);
        Assert.NotSame(first, r.Svc.ListFor(owner));
        Assert.Equal(2, r.Svc.ListFor(owner).Count);
    }

    [Fact]
    public void Only_a_ready_summon_is_a_pose_source()
    {
        var r = new SummonRig();
        var s = r.Svc.Summon(new object(), Qeno, null)!;
        Assert.Null(r.Svc.PoseInfo(s.Id.Value));
        r.Land();
        var info = r.Svc.PoseInfo(s.Id.Value)!;
        Assert.Same(r.Backend.Builds[0].TheModel, info.Model);
        Assert.Equal(2, info.Gender);
        s.Release();
        Assert.Null(r.Svc.PoseInfo(s.Id.Value));
    }

    [Fact]
    public void Ready_summons_are_reasserted_on_the_slow_timer_only()
    {
        var r = new SummonRig();
        r.Svc.Summon(new object(), Qeno, null);
        r.Land();   // the landing pass (1) + the timer pass in the same tick (2)
        var b = r.Backend.Builds[0];
        r.Svc.Tick();   // same instant: nothing
        r.Svc.Tick();
        Assert.Equal(2, b.Reasserts);
        r.NowMs += SummonService.ReassertMs;
        r.Svc.Tick();
        Assert.Equal(3, b.Reasserts);
    }

    [Fact]
    public void PlayIdle_works_only_when_ready()
    {
        var r = new SummonRig();
        var s = r.Svc.Summon(new object(), Qeno, null)!;
        Assert.False(s.PlayIdle());
        r.Land();
        Assert.True(s.PlayIdle());
        s.Release();
        Assert.False(s.PlayIdle());
        Assert.Equal(1, r.Backend.Builds[0].Idles);
    }

    [Fact]
    public void A_search_inside_the_cooldown_is_answered_at_once_without_asking_the_game()
    {
        var r = new SummonRig();
        var first = r.Svc.Search("Qeno")!;
        Assert.Equal(SummonSearchState.Searching, first.State);
        var second = r.Svc.Search("Qeno")!;
        Assert.Equal(SummonSearchState.Cooldown, second.State);
        Assert.True(second.CooldownSeconds > 9f);
        Assert.Single(r.Backend.Searches);
        Assert.Null(r.Svc.Search("  "));
    }

    // fw 2.38.0 fix: SearchFriend is name-only on the server; a UID goes to a social-data lookup that does not use the
    // game's search cooldown — it neither waits for it nor starts it, but still waits for a search in flight (one Lua slot).
    [Fact]
    public void A_uid_search_skips_the_cooldown_but_not_a_search_in_flight()
    {
        var r = new SummonRig();
        var uid = r.Svc.Search(" 4071234 ")!;
        Assert.Equal(SummonSearchState.Searching, uid.State);
        Assert.Equal(0f, r.Svc.SearchCooldown);                // a UID search starts no cooldown
        Assert.Equal(SummonSearchState.Cooldown, r.Svc.Search("4071234")!.State);   // one in flight
        r.Backend.Searches[0].Matches = new[] { new SummonMatch(Qeno, 4071234, "Qeno", 1, "Stormblade", 60) };
        r.Backend.Searches[0].Answer = SummonSearchState.Found;   // Cd 0: a UID hit
        r.Svc.Tick();
        Assert.Equal(0f, r.Svc.SearchCooldown);
        r.Svc.Search("Qeno");                                  // a name search starts the cooldown …
        r.Backend.Searches[1].Answer = SummonSearchState.NoneFound;
        r.Backend.Searches[1].Cd = 10f;
        r.Svc.Tick();
        Assert.Equal(SummonSearchState.Cooldown, r.Svc.Search("Mira")!.State);
        Assert.Equal(SummonSearchState.Searching, r.Svc.Search("4071234")!.State);   // … which a UID ignores
        Assert.Equal(3, r.Backend.Searches.Count);
    }

    [Theory]
    [InlineData("4071234", true)]
    [InlineData("  12  ", true)]
    [InlineData("999999999999999", true)]      // 15 digits
    [InlineData("1000000000000000", false)]    // 16 digits
    [InlineData("0", false)]
    [InlineData("12a", false)]
    [InlineData("Qeno", false)]
    [InlineData("+12", false)]
    public void Uid_text_rule(string text, bool expected) => Assert.Equal(expected, SummonService.IsUid(text));

    [Fact]
    public void A_search_answer_raises_Changed_once_and_re_anchors_the_cooldown()
    {
        var r = new SummonRig();
        var s = r.Svc.Search("Qeno")!;
        var changed = 0;
        s.Changed += () => changed++;
        var job = r.Backend.Searches[0];
        job.Matches = new[] { new SummonMatch(Qeno, 123, "Qeno", 1, "Stormblade", 60) };
        job.Cd = 4f;
        job.Answer = SummonSearchState.Found;
        r.NowMs += 1_000;
        r.Svc.Tick();
        r.Svc.Tick();
        Assert.Equal(1, changed);
        Assert.Equal(SummonSearchState.Found, s.State);
        Assert.Single(s.Matches);
        Assert.Equal(3f, r.Svc.SearchCooldown, 2);   // started 1 s ago with a 4 s cooldown
        r.NowMs += 3_000;
        Assert.Equal(0f, r.Svc.SearchCooldown);
    }

    [Fact]
    public void A_summons_portrait_comes_from_its_build_until_released()
    {
        var r = new SummonRig();
        var s = r.Svc.Summon(new object(), Qeno, null)!;
        var tex = new object();
        r.Backend.Builds[0].PortraitTex = tex;
        Assert.Same(tex, s.Portrait(out _));   // already while loading: the look arrived first
        r.Land();
        Assert.Same(tex, s.Portrait(out var uv));
        Assert.Equal(new UvRect(0f, 0f, 1f, 1f), uv);
        s.Release();
        Assert.Null(s.Portrait(out uv));
        Assert.Equal(new UvRect(0f, 0f, 1f, 1f), uv);
    }

    // 2.40.0: ShowWeapon reaches the build (default off = weapon hidden, unchanged for every older caller).
    [Fact]
    public void ShowWeapon_is_passed_to_the_build_and_defaults_off()
    {
        var r = new SummonRig();
        r.Svc.Summon(new object(), Qeno, null);
        r.Svc.Summon(new object(), Qeno, new SummonOptions());
        r.Svc.Summon(new object(), Qeno, new SummonOptions { ShowWeapon = true });
        Assert.Equal(new[] { false, false, true }, r.Backend.Places.Select(p => p.ShowWeapon).ToArray());
    }
}
