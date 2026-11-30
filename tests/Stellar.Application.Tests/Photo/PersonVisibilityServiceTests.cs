using System;
using System.Collections.Generic;
using System.Linq;
using Stellar.Abstractions.Domain;
using Stellar.Application.Abstractions;
using Stellar.Application.Hosting;
using Stellar.Application.Services;
using Xunit;

namespace Stellar.Application.Tests.Photo;

// IPersonVisibility (2.37.0): the hide list / keep set rules, the show-only layer override, posing, reset and unload.
public sealed class PersonVisibilityServiceTests
{
    private const long Me = 0x10280, A = 0x20280, B = 0x30280, Npc = 0x40002, Monster = 0x50040;

    private sealed class FakePeople : IPersonHideBackend
    {
        public readonly List<PersonHideRequest> Applied = new();
        public int Now;
        public void Apply(PersonHideRequest request) => Applied.Add(request);
        public int HiddenNow => Now;
        public event Action? HiddenNowChanged;
        public void RaiseCount(int n) { Now = n; HiddenNowChanged?.Invoke(); }
        public PersonHideRequest Last => Applied[^1];
    }

    private sealed class FakeLayers : IVisibilityBackend
    {
        public readonly List<VisibilityLayers> Calls = new();
        public VisibilityLayers Apply(VisibilityLayers requested) { Calls.Add(requested); return requested; }
        public VisibilityLayers Reassert(VisibilityLayers requested) => requested;
        public VisibilityLayers Available => (VisibilityLayers)int.MaxValue;
        public bool HasPendingRestore => false;
    }

    private static (PersonVisibilityService Svc, FakePeople People, SceneVisibilityService Scene, FakeLayers Layers) Make()
    {
        var people = new FakePeople();
        var layers = new FakeLayers();
        var scene = new SceneVisibilityService(layers);
        return (new PersonVisibilityService(people, scene, _ => { }), people, scene, layers);
    }

    private static EntityId Id(long v) => new(v);

    // ── PersonHideRequest (pure rule) ──────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Hide_list_hides_only_the_listed()
    {
        var r = new PersonHideRequest(new[] { A }, null);
        Assert.True(r.Hides(A));
        Assert.False(r.Hides(B));
        Assert.False(r.ShowOnly);
        Assert.True(r.Active);
    }

    [Fact]
    public void Show_only_hides_everyone_not_kept_and_ignores_the_list()
    {
        var r = new PersonHideRequest(new[] { B }, new[] { Me, B });
        Assert.False(r.Hides(Me));
        Assert.False(r.Hides(B));   // the list is unused while show-only is on
        Assert.True(r.Hides(A));
        Assert.True(r.Hides(Npc));
        Assert.True(r.ShowOnly);
    }

    [Fact]
    public void Empty_keep_set_is_active_and_hides_everyone()
    {
        var r = new PersonHideRequest(Array.Empty<long>(), Array.Empty<long>());
        Assert.True(r.Active);
        Assert.True(r.Hides(Me));
    }

    [Fact]
    public void None_hides_nobody()
    {
        Assert.False(PersonHideRequest.None.Active);
        Assert.False(PersonHideRequest.None.Hides(A));
    }

    [Fact]
    public void Request_copies_its_inputs()
    {
        var list = new List<long> { A };
        var r = new PersonHideRequest(list, null);
        list.Add(B);
        Assert.False(r.Hides(B));
    }

    // ── ShowOnlyLayers (pure) ──────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Show_only_sets_the_people_layers_aside_but_keeps_the_rest()
    {
        var all = VisibilityLayers.SelfCharacter | VisibilityLayerSets.PlayerGroups | VisibilityLayers.NonPlayers |
                  VisibilityLayers.OtherPlayers | VisibilityLayers.KeepParty | VisibilityLayers.Enemies |
                  VisibilityLayers.OwnSpiritEcho | VisibilityLayers.OtherSpiritEchoes | VisibilityLayers.Weapons |
                  VisibilityLayers.Nameplates | VisibilityLayers.EffectsOthers;
        var masked = ShowOnlyLayers.Mask(all);
        Assert.Equal(VisibilityLayers.Enemies | VisibilityLayers.OwnSpiritEcho | VisibilityLayers.OtherSpiritEchoes |
                     VisibilityLayers.Weapons | VisibilityLayers.Nameplates | VisibilityLayers.EffectsOthers, masked);
    }

    [Fact]
    public void Legacy_self_keeps_its_spirit_echo_half()
    {
        Assert.Equal(VisibilityLayers.OwnSpiritEcho, ShowOnlyLayers.Mask(VisibilityLayers.Self));
    }

    // ── service ────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void SetHidden_pushes_one_request_and_reports_changes_only()
    {
        var (s, people, _, _) = Make();
        var changed = 0;
        s.Changed += () => changed++;
        Assert.True(s.SetHidden(Id(A), true));
        Assert.False(s.SetHidden(Id(A), true));
        Assert.False(s.SetHidden(EntityId.None, true));
        Assert.Single(people.Applied);
        Assert.Equal(1, changed);
        Assert.Equal(new[] { Id(A) }, s.Hidden.ToArray());
        Assert.True(people.Last.Hides(A));
    }

    [Fact]
    public void Hidden_view_is_the_same_instance_until_it_changes()
    {
        var (s, _, _, _) = Make();
        s.SetHidden(Id(A), true);
        var first = s.Hidden;
        Assert.Same(first, s.Hidden);
        s.SetHidden(Id(B), true);
        Assert.NotSame(first, s.Hidden);
    }

    [Fact]
    public void Show_only_masks_the_scene_people_layers_and_restores_them_when_off()
    {
        var (s, people, scene, layers) = Make();
        scene.Hide(VisibilityLayers.Strangers | VisibilityLayers.Enemies);
        s.SetShowOnly(new[] { Id(Me) });
        Assert.Equal(VisibilityLayers.Enemies, layers.Calls[^1]);
        Assert.Equal(VisibilityLayers.Enemies, scene.Hidden);
        Assert.True(people.Last.ShowOnly);
        s.SetShowOnly(null);
        Assert.Equal(VisibilityLayers.Strangers | VisibilityLayers.Enemies, layers.Calls[^1]);
        Assert.Null(s.ShowOnly);
    }

    [Fact]
    public void Same_keep_set_is_not_pushed_again()
    {
        var (s, people, _, _) = Make();
        s.SetShowOnly(new[] { Id(Me), Id(A) });
        s.SetShowOnly(new[] { Id(A), Id(Me) });
        Assert.Single(people.Applied);
    }

    [Fact]
    public void Each_mode_keeps_its_own_list()
    {
        var (s, people, _, _) = Make();
        s.SetHidden(Id(A), true);
        s.SetShowOnly(new[] { Id(Me) });
        Assert.Equal(new[] { Id(A) }, s.Hidden.ToArray());   // kept, unused
        s.SetShowOnly(null);
        Assert.True(people.Last.Hides(A));
        Assert.False(people.Last.ShowOnly);
    }

    [Fact]
    public void Posing_a_hidden_person_takes_them_off_the_list()
    {
        var (s, people, _, _) = Make();
        s.SetHidden(Id(A), true);
        s.OnPosing(A);
        Assert.Empty(s.Hidden);
        Assert.False(people.Last.Hides(A));
        var pushes = people.Applied.Count;
        s.OnPosing(B);   // not hidden: nothing to do
        Assert.Equal(pushes, people.Applied.Count);
    }

    [Fact]
    public void Posing_in_show_only_keeps_the_person()
    {
        var (s, people, _, _) = Make();
        s.SetShowOnly(new[] { Id(Me) });
        s.OnPosing(Npc);
        Assert.Contains(Id(Npc), s.ShowOnly!);
        Assert.False(people.Last.Hides(Npc));
    }

    [Fact]
    public void ShowAll_clears_both_and_ends_show_only()
    {
        var (s, people, scene, layers) = Make();
        scene.Hide(VisibilityLayers.Friends);
        s.SetHidden(Id(A), true);
        s.SetShowOnly(new[] { Id(Me) });
        s.ShowAll();
        Assert.Empty(s.Hidden);
        Assert.Null(s.ShowOnly);
        Assert.False(people.Last.Active);
        Assert.Equal(VisibilityLayers.Friends, layers.Calls[^1]);
    }

    [Fact]
    public void Reset_with_nothing_held_is_silent()
    {
        var (s, people, _, _) = Make();
        var changed = 0;
        s.Changed += () => changed++;
        s.ResetAll();
        Assert.Empty(people.Applied);
        Assert.Equal(0, changed);
    }

    [Fact]
    public void Backend_count_change_is_reported()
    {
        var (s, people, _, _) = Make();
        var changed = 0;
        s.Changed += () => changed++;
        people.RaiseCount(14);
        Assert.Equal(14, s.HiddenNow);
        Assert.Equal(1, changed);
    }

    [Fact]
    public void Throwing_handler_does_not_break_the_service()
    {
        var (s, _, _, _) = Make();
        s.Changed += () => throw new InvalidOperationException();
        Assert.True(s.SetHidden(Id(A), true));
    }

    [Fact]
    public void Monster_ids_are_still_listed_but_the_backend_decides_kinds()
    {
        // The service holds ids only; skipping monsters is the game side's job (it asks the rule for players / NPCs).
        var (s, people, _, _) = Make();
        s.SetHidden(Id(Monster), true);
        Assert.True(people.Last.Hides(Monster));
    }

    // ── per-plugin façade ──────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Plugin_unload_shows_everyone_it_hid_and_drops_its_handlers()
    {
        var (s, people, _, _) = Make();
        var facade = new PluginPersonVisibility(s);
        var calls = 0;
        facade.Changed += () => calls++;
        facade.SetHidden(Id(A), true);
        facade.ReleaseAll();
        Assert.Empty(s.Hidden);
        Assert.False(people.Last.Active);
        var before = calls;
        s.SetHidden(Id(B), true);
        Assert.Equal(before, calls);
    }

    [Fact]
    public void Plugin_unload_without_changes_leaves_others_alone()
    {
        var (s, _, _, _) = Make();
        s.SetHidden(Id(A), true);   // another plugin
        var facade = new PluginPersonVisibility(s);
        facade.ReleaseAll();
        Assert.Single(s.Hidden);
    }
}
